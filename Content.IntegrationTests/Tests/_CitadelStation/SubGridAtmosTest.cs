using System.Linq;
using System.Numerics;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Content.Shared.Atmos.Components;

namespace Content.IntegrationTests.Tests._CitadelStation;

/// <summary>
/// SubGrid atmos: exposed tiles share the host tile's mixture, tiles over space get space,
/// sealed rooms keep their own air and dump it into the host when opened.
/// </summary>
[TestFixture]
public sealed class SubGridAtmosTest
{
    [Test]
    public async Task ExposedSealedAndSpaceTiles()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var atmos = entMan.System<AtmosphereSystem>();
        var mapSys = entMan.System<SharedMapSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();

        var testMap = await pair.CreateTestMap();
        var host = testMap.Grid;
        EntityUid sub = default;
        EntityUid centerWall = default;

        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);

            // Host floor: x -3..2, y -2..4. Everything at x >= 3 is space.
            for (var x = -3; x <= 2; x++)
            for (var y = -2; y <= 4; y++)
            {
                mapSys.SetTile(host.Owner, host.Comp, new Vector2i(x, y), plating);
            }

            entMan.EnsureComponent<GridAtmosphereComponent>(host);
            entMan.EnsureComponent<GasTileOverlayComponent>(host);

            // SubGrid: row y=0 from x=0..5 (half over host, half over space)
            // plus a 3x3 walled room at x 0..2, y 1..3 with a sealed centre (1,2).
            var subGrid = server.MapMan.CreateGridEntity(testMap.MapId);
            sub = subGrid.Owner;
            for (var x = 0; x <= 5; x++)
            {
                mapSys.SetTile(sub, subGrid.Comp, new Vector2i(x, 0), plating);
            }

            for (var x = 0; x <= 2; x++)
            for (var y = 1; y <= 3; y++)
            {
                mapSys.SetTile(sub, subGrid.Comp, new Vector2i(x, y), plating);
            }

            for (var x = 0; x <= 2; x++)
            for (var y = 1; y <= 3; y++)
            {
                if (x == 1 && y == 2)
                    continue;

                var wall = entMan.SpawnEntity("WallSolid", new EntityCoordinates(sub, x + 0.5f, y + 0.5f));
                if (x == 1 && y == 1)
                    centerWall = wall;
            }

            entMan.AddComponent<SubGridComponent>(sub);
        });

        // Let both grids build their tile atmospheres.
        await server.WaitRunTicks(30);

        await server.WaitPost(() =>
        {
            // Expedition-style planet: the map itself has breathable air.
            var planetAir = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            planetAir.AdjustMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            planetAir.AdjustMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
            atmos.SetMapAtmosphere(testMap.MapUid, false, planetAir);

            foreach (var tile in mapSys.GetAllTiles(host.Owner, host.Comp))
            {
                var mix = atmos.GetTileMixture(host.Owner, testMap.MapUid, tile.GridIndices);
                Assert.That(mix, Is.Not.Null);
                mix!.AdjustMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard - mix.GetMoles(Gas.Oxygen));
                mix.AdjustMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard - mix.GetMoles(Gas.Nitrogen));
            }
        });

        await server.WaitRunTicks(30);

        await server.WaitAssertion(() =>
        {
            var exposed = atmos.GetTileMixture(sub, testMap.MapUid, new Vector2i(1, 0));
            var hostUnder = atmos.GetTileMixture(host.Owner, testMap.MapUid, new Vector2i(1, 0));
            Assert.That(exposed, Is.Not.Null);
            Assert.That(ReferenceEquals(exposed, hostUnder), Is.True,
                "Exposed SubGrid tile over the station must share the station tile's mixture.");
            Assert.That(exposed!.Pressure, Is.GreaterThan(90f));

            // Past the station edge there is no host tile: the pad takes the planet (map) air.
            var overPlanet = atmos.GetTileMixture(sub, testMap.MapUid, new Vector2i(4, 0));
            Assert.That(overPlanet, Is.Not.Null);
            Assert.That(overPlanet!.Immutable, Is.True,
                "Exposed SubGrid tile outside the station must use the map atmosphere.");
            Assert.That(overPlanet.Pressure, Is.GreaterThan(90f));

            var sealedMix = atmos.GetTileMixture(sub, testMap.MapUid, new Vector2i(1, 2));
            var hostUnderRoom = atmos.GetTileMixture(host.Owner, testMap.MapUid, new Vector2i(1, 2));
            Assert.That(sealedMix, Is.Not.Null);
            Assert.That(ReferenceEquals(sealedMix, hostUnderRoom), Is.False,
                "Sealed SubGrid room must keep its own air.");
            Assert.That(sealedMix!.Immutable, Is.False);

            sealedMix.AdjustMoles(Gas.Plasma, 50f);
        });

        await server.WaitRunTicks(30);

        await server.WaitAssertion(() =>
        {
            var sealedMix = atmos.GetTileMixture(sub, testMap.MapUid, new Vector2i(1, 2));
            Assert.That(sealedMix!.GetMoles(Gas.Plasma), Is.EqualTo(50f).Within(0.5f),
                "Gas inside a sealed SubGrid room must stay there.");

            Assert.That(HostPlasma(), Is.LessThan(0.01f),
                "Sealed room gas must not leak into the station.");

            // Breach the room towards the open row.
            entMan.DeleteEntity(centerWall);
        });

        // Short wait: the station keeps simulating and slowly vents plasma to the planet edge.
        await server.WaitRunTicks(3);

        await server.WaitAssertion(() =>
        {
            var opened = atmos.GetTileMixture(sub, testMap.MapUid, new Vector2i(1, 2));
            var hostUnderRoom = atmos.GetTileMixture(host.Owner, testMap.MapUid, new Vector2i(1, 2));
            Assert.That(ReferenceEquals(opened, hostUnderRoom), Is.True,
                "Opened room tile must now share the station tile's mixture.");

            Assert.That(HostPlasma(), Is.EqualTo(50f).Within(10f),
                "Room air must be released into the station, not deleted.");
        });

        float HostPlasma()
        {
            return mapSys.GetAllTiles(host.Owner, host.Comp)
                .Sum(t => atmos.GetTileMixture(host.Owner, testMap.MapUid, t.GridIndices)?.GetMoles(Gas.Plasma) ?? 0f);
        }

        await pair.CleanReturnAsync();
    }
}
