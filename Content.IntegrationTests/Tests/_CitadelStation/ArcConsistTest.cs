using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._CitadelStation.SubGrid.Arc;
using Content.Shared.DeviceLinking;
using Content.Shared._CitadelStation.SubGrid;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._CitadelStation;

/// <summary>Coupled platforms never overlap (even on a 90° bend) and walls on the path stop the hover.</summary>
[TestFixture]
public sealed class ArcConsistTest
{
    private static void Link(IEntityManager entMan, EntityUid a, EntityUid b) =>
        entMan.System<SharedDeviceLinkSystem>().SaveLinks(null, a, b,
            new List<(string, string)> { (ArcNetworkSystem.PathOut, ArcNetworkSystem.PathIn) });

    private static (Vector2 Centre, Angle Rot, Vector2 Half) Footprint(IEntityManager entMan, SharedTransformSystem xform, EntityUid platform)
    {
        var grid = entMan.GetComponent<MapGridComponent>(platform);
        var mat = xform.GetWorldMatrix(platform);
        return (Vector2.Transform(grid.LocalAABB.Center, mat), xform.GetWorldRotation(platform), grid.LocalAABB.Size / 2f);
    }

    [Test]
    public async Task PlatformsNeverOverlapOnBend()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var mapSys = entMan.System<SharedMapSystem>();
        var xformSys = entMan.System<SharedTransformSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();
        var testMap = await pair.CreateTestMap();
        var host = testMap.Grid.Owner;

        EntityUid a = default, b = default, c = default;
        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);
            for (var x = -8; x <= 22; x++)
            for (var y = -22; y <= 6; y++)
            {
                mapSys.SetTile(host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            // A ---- B
            //        |   (sharp 90° bend at B)
            //        C
            a = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 0.5f, 0.5f));
            b = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 14.5f, 0.5f));
            c = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 14.5f, -16.5f));
            Link(entMan, a, b);
            Link(entMan, b, c);
        });
        await server.WaitRunTicks(5);

        var trains = entMan.System<ArcTrainSystem>();
        Entity<ArcTrainComponent> train = default;
        await server.WaitPost(() =>
        {
            var cells = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.ArcHover);
            Assert.That(trains.TryBuild(b, cells, 3, out var error), Is.True, error);
            train = trains.FindTrain(b)!.Value;
            // Built at B facing away from its first link; send it round the bend to whichever end is not first.
            Assert.That(trains.CallTo(c), Is.True);
        });

        var worstOverlaps = 0;
        var reached = false;
        for (var t = 0; t < 400 && !reached; t++)
        {
            await server.WaitRunTicks(1);
            await server.WaitPost(() =>
            {
                var feet = train.Comp.Platforms.Select(p => Footprint(entMan, xformSys, p)).ToList();
                for (var i = 0; i < feet.Count; i++)
                for (var j = i + 1; j < feet.Count; j++)
                {
                    if (ArcTrainSystem.ObbOverlap(feet[i].Centre, feet[i].Rot, feet[i].Half - new Vector2(0.02f),
                            feet[j].Centre, feet[j].Rot, feet[j].Half - new Vector2(0.02f)))
                        worstOverlaps++;
                }

                reached = train.Comp.Dwelling && (feet[0].Centre - xformSys.GetWorldPosition(c)).Length() < 0.3f;
            });
        }

        Assert.That(reached, Is.True, "Train should get round the bend to C.");
        Assert.That(worstOverlaps, Is.Zero, "Coupled platforms must never overlap.");
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task WallStopsHover()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var mapSys = entMan.System<SharedMapSystem>();
        var xformSys = entMan.System<SharedTransformSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();
        var testMap = await pair.CreateTestMap();
        var host = testMap.Grid.Owner;

        EntityUid a = default, b = default;
        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);
            for (var x = -6; x <= 30; x++)
            for (var y = -6; y <= 6; y++)
            {
                mapSys.SetTile(host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            a = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 0.5f, 0.5f));
            b = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 26.5f, 0.5f));
            Link(entMan, a, b);

            // A wall across the path at x = 14.
            for (var y = -4; y <= 4; y++)
                entMan.SpawnEntity("WallReinforced", new EntityCoordinates(host, 14.5f, y + 0.5f));
        });
        await server.WaitRunTicks(5);

        var trains = entMan.System<ArcTrainSystem>();
        Entity<ArcTrainComponent> train = default;
        await server.WaitPost(() =>
        {
            var cells = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.ArcHover);
            Assert.That(trains.TryBuild(a, cells, 1, out var error), Is.True, error);
            train = trains.FindTrain(a)!.Value;
            Assert.That(trains.CallTo(b), Is.True);
        });

        await server.WaitRunTicks(300);

        await server.WaitAssertion(() =>
        {
            var grid = entMan.GetComponent<MapGridComponent>(train.Comp.Platforms[0]);
            var mat = xformSys.GetWorldMatrix(train.Comp.Platforms[0]);
            var maxX = new[]
            {
                grid.LocalAABB.BottomLeft, grid.LocalAABB.BottomRight, grid.LocalAABB.TopLeft, grid.LocalAABB.TopRight,
            }.Max(p => Vector2.Transform(p, mat).X);

            Assert.That(maxX, Is.LessThanOrEqualTo(14.05f), "Hover must stop at the wall, not pass through it.");
            Assert.That(maxX, Is.GreaterThan(12f), "It should have driven up to the wall.");
        });

        await pair.CleanReturnAsync();
    }
}
