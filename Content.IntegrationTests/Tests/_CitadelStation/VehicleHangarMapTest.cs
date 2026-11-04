using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._CitadelStation.SubGrid.Arc;
using Content.Server.Power.Components;
using Content.Shared._CitadelStation.SubGrid;
using Content.Shared._CitadelStation.SubGrid.Arc;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._CitadelStation;

/// <summary>
/// The VehicleHangar test map: two facing stations, powered fabricators, an arc hover room on each with a
/// linked stop network across the gap, and a hover that can actually ride from one station to the other.
/// </summary>
[TestFixture]
public sealed class VehicleHangarMapTest
{
    [Test]
    public async Task TwinHangarsWork()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var loader = entMan.System<MapLoaderSystem>();
        var mapSys = entMan.System<SharedMapSystem>();
        var xformSys = entMan.System<SharedTransformSystem>();

        MapId mapId = default;
        await server.WaitPost(() =>
        {
            Assert.That(loader.TryLoadMap(new ResPath("/Maps/_CitadelStation/Test/vehiclehangar.yml"), out var map, out var grids), Is.True);
            Assert.That(grids, Has.Count.EqualTo(2), "Two facing stations.");
            mapId = entMan.GetComponent<MapComponent>(map!.Value).MapId;
            mapSys.InitializeMap(mapId);
            mapSys.SetPaused(mapId, false);
        });

        // Power networks settle.
        await server.WaitRunTicks(60);

        var network = entMan.System<ArcNetworkSystem>();
        var trains = entMan.System<ArcTrainSystem>();
        var consoles = entMan.System<ArcStopConsoleSystem>();

        var roomStops = new List<EntityUid>();
        await server.WaitAssertion(() =>
        {
            // Fabricators: one per station, powered without placing any cable by hand.
            var pads = 0;
            var q = entMan.EntityQueryEnumerator<SubGridPadComponent, ApcPowerReceiverComponent>();
            while (q.MoveNext(out _, out _, out var power))
            {
                pads++;
                Assert.That(power.Powered, Is.True, "Fabricator must be powered by the map's LV network.");
            }

            Assert.That(pads, Is.EqualTo(2));

            // Stops: room + pier on each station, all one network.
            var stops = new List<EntityUid>();
            var s = entMan.EntityQueryEnumerator<ArcStopComponent>();
            while (s.MoveNext(out var uid, out _))
                stops.Add(uid);
            Assert.That(stops, Has.Count.EqualTo(4));
            network.Rebuild();
            Assert.That(network.GetNetwork(stops[0]), Has.Count.EqualTo(4), "All four stops are linked into one network.");

            // Exactly one cross-grid link -> one rope between the stations.
            var ropes = 0;
            foreach (var a in stops)
            {
                foreach (var b in entMan.GetComponent<ArcStopComponent>(a).Links)
                {
                    if (a.Id < b.Id && network.HasRope(a, b))
                        ropes++;
                }
            }

            Assert.That(ropes, Is.EqualTo(1), "The pier-to-pier link ropes the stations together.");

            // Room stops are the ones with a console controlling them.
            var c = entMan.EntityQueryEnumerator<ArcStopConsoleComponent>();
            while (c.MoveNext(out var uid, out var comp))
            {
                var home = consoles.GetHomeStop((uid, comp));
                Assert.That(home, Is.Not.Null, "Console must find its stop.");
                roomStops.Add(home!.Value);
            }

            Assert.That(roomStops.Distinct().Count(), Is.EqualTo(2));
            Assert.That(entMan.GetComponent<TransformComponent>(roomStops[0]).GridUid,
                Is.Not.EqualTo(entMan.GetComponent<TransformComponent>(roomStops[1]).GridUid));

            // Build a hover in station A's room and send it to station B's room.
            var cells = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.ArcHover);
            Assert.That(trains.TryBuild(roomStops[0], cells, 2, out var error), Is.True, error);
            Assert.That(trains.CallTo(roomStops[1]), Is.True);
        });

        var arrived = false;
        for (var i = 0; i < 30 && !arrived; i++)
        {
            await server.WaitRunTicks(30);
            await server.WaitPost(() =>
            {
                var train = trains.FindTrain(roomStops[1])!.Value;
                var leader = train.Comp.Platforms[0];
                var grid = entMan.GetComponent<MapGridComponent>(leader);
                var centre = Vector2.Transform(grid.LocalAABB.Center, xformSys.GetWorldMatrix(leader));
                arrived = (centre - xformSys.GetWorldPosition(roomStops[1])).Length() < 0.3f;
            });
        }

        Assert.That(arrived, Is.True, "Hover must ride from station A's room to station B's room.");
        await pair.CleanReturnAsync();
    }
}
