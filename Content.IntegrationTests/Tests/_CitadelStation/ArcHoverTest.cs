using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._CitadelStation.SubGrid.Arc;
using Content.Server._CitadelStation.SubGrid.Systems;
using Content.Shared.DeviceLinking;
using Content.Shared._CitadelStation.SubGrid;
using Content.Shared._CitadelStation.SubGrid.Arc;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._CitadelStation;

/// <summary>
/// Arc hover network: multitool links make a path graph, a built hover rides it to called stops with its
/// coupled platforms behind, one hover per network, unlinking derails it, links between grids are ropes.
/// </summary>
[TestFixture]
public sealed class ArcHoverTest
{
    private static void Link(IEntityManager entMan, EntityUid a, EntityUid b)
    {
        entMan.System<SharedDeviceLinkSystem>().SaveLinks(null, a, b,
            new List<(string, string)> { (ArcNetworkSystem.PathOut, ArcNetworkSystem.PathIn) });
    }

    [Test]
    public async Task RideCallScheduleAndDerail()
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
            for (var x = -6; x <= 18; x++)
            for (var y = -6; y <= 18; y++)
            {
                mapSys.SetTile(host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            // A --- B
            //       |
            //       C
            a = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 0.5f, 12.5f));
            b = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 12.5f, 12.5f));
            c = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 12.5f, 0.5f));
            Link(entMan, a, b);
            Link(entMan, c, b); // direction doesn't matter: links are undirected paths
        });
        await server.WaitRunTicks(5);

        var network = entMan.System<ArcNetworkSystem>();
        var trains = entMan.System<ArcTrainSystem>();

        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.GetComponent<ArcStopComponent>(b).Links, Is.EquivalentTo(new[] { a, c }));
            Assert.That(network.GetNetwork(a), Has.Count.EqualTo(3));
            Assert.That(network.ShortestPath(a, c), Is.EqualTo(new List<EntityUid> { a, b, c }));

            var cells = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.ArcHover);
            Assert.That(trains.TryBuild(a, cells, 2, out var error), Is.True, error);
            Assert.That(trains.TryBuild(c, cells, 1, out error), Is.False, "One hover per network.");
            Assert.That(error, Is.EqualTo("arc-build-exists"));
        });

        await server.WaitRunTicks(5);

        Entity<ArcTrainComponent> train = default;
        await server.WaitAssertion(() =>
        {
            var found = trains.FindTrain(c);
            Assert.That(found, Is.Not.Null);
            train = found!.Value;
            Assert.That(train.Comp.Platforms, Has.Count.EqualTo(2));
            Assert.That(trains.CallTo(c), Is.True);
        });

        // A -> B -> C is 24 tiles at up to 8 tiles/s: well within 10 s.
        await server.WaitRunTicks(300);

        await server.WaitAssertion(() =>
        {
            var leaderCentre = PlatformCentre(entMan, xformSys, train.Comp.Platforms[0]);
            var cPos = xformSys.GetWorldPosition(c);
            Assert.That((leaderCentre - cPos).Length(), Is.LessThan(0.2f), "Hover must stop exactly at the called stop.");
            Assert.That(train.Comp.Dwelling, Is.True);

            // Coupled platform trails behind along the path (on the B-C segment, north of the leader).
            var follower = PlatformCentre(entMan, xformSys, train.Comp.Platforms[1]);
            Assert.That((follower - leaderCentre).Length(), Is.EqualTo(train.Comp.Spacing).Within(0.3f));
            Assert.That(follower.Y, Is.GreaterThan(leaderCentre.Y), "Follower is behind the leader on the path it came along.");
            Assert.That(MathF.Abs(follower.X - cPos.X), Is.LessThan(0.3f), "Follower stays on the path.");

            // Facing: hover came from B (north) to C, so it faces south.
            var rot = xformSys.GetWorldRotation(train.Comp.Platforms[0]);
            var forward = rot.RotateVec(new Vector2(0f, 1f));
            Assert.That(forward.Y, Is.LessThan(-0.9f));
        });

        // Schedule: loop A <-> C. It must leave C and eventually reach A.
        await server.WaitPost(() =>
            trains.SetSchedule(train, new List<(EntityUid, float)> { (a, 1f), (c, 1f) }, true));
        var reachedA = false;
        for (var i = 0; i < 20 && !reachedA; i++)
        {
            await server.WaitRunTicks(30);
            await server.WaitPost(() =>
            {
                var centre = PlatformCentre(entMan, xformSys, train.Comp.Platforms[0]);
                reachedA = (centre - xformSys.GetWorldPosition(a)).Length() < 0.3f;
            });
        }

        Assert.That(reachedA, Is.True, "Scheduled hover must travel to the next stop in its loop.");

        // Cut the network under it: derailed, platforms lose support (decay).
        await server.WaitPost(() =>
        {
            var links = entMan.System<SharedDeviceLinkSystem>();
            links.RemoveSinkFromSource(a, b);
            links.RemoveSinkFromSource(c, b);
            network.Rebuild();
        });
        await server.WaitRunTicks(5);
        await server.WaitAssertion(() =>
        {
            Assert.That(trains.OnNetwork(train.Comp), Is.False);
            Assert.That(entMan.System<SubGridDecaySystem>().IsSupported(train.Comp.Platforms[0]), Is.False,
                "A hover without a network falls apart like a pad without a core.");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Travel must be smooth (leader advances every tick, never steps back) and the pilot console on a
    /// platform must drive it.
    /// </summary>
    [Test]
    public async Task SmoothTravelAndPilotConsole()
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
            for (var x = -6; x <= 40; x++)
            for (var y = -4; y <= 4; y++)
            {
                mapSys.SetTile(host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            a = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 0.5f, 0.5f));
            b = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 36.5f, 0.5f));
            Link(entMan, a, b);
        });
        await server.WaitRunTicks(5);

        var trains = entMan.System<ArcTrainSystem>();
        Entity<ArcTrainComponent> train = default;
        await server.WaitPost(() =>
        {
            var cells = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.ArcHover);
            Assert.That(trains.TryBuild(a, cells, 1, out var error), Is.True, error);
            train = trains.FindTrain(a)!.Value;

            // The platform's pilot console only works on an enabled shuttle.
            var shuttle = entMan.GetComponent<Content.Server.Shuttles.Components.ShuttleComponent>(train.Comp.Platforms[0]);
            Assert.That(shuttle.Enabled, Is.True, "Arc platforms must be pilotable from their console.");
            Assert.That(trains.CallTo(b), Is.True);
        });

        var xs = new List<float>();
        for (var i = 0; i < 90; i++)
        {
            await server.WaitRunTicks(1);
            await server.WaitPost(() => xs.Add(xformSys.GetWorldPosition(train.Comp.Platforms[0]).X));
        }

        // Moving east the whole time: never a step back, no stalls once under way.
        var steps = xs.Zip(xs.Skip(1), (p, n) => n - p).ToList();
        TestContext.Out.WriteLine("steps: " + string.Join(" ", steps.Select(d => d.ToString("F3"))));
        Assert.That(steps.Min(), Is.GreaterThanOrEqualTo(-0.001f), "Hover jittered backwards.");
        // Smooth: per-tick speed changes only by the acceleration, never jumps (jitter = alternating steps).
        var jerk = steps.Zip(steps.Skip(1), (p, n) => MathF.Abs(n - p)).Max();
        Assert.That(jerk, Is.LessThan(0.01f), "Hover motion must be smooth (no jitter).");
        Assert.That(steps.Skip(10).Min(), Is.GreaterThan(0f), "Once under way it keeps moving.");

        // Pilot console: reverse throttle takes over from the autopilot and moves it back west.
        var peak = float.MinValue;
        for (var i = 0; i < 150; i++)
        {
            await server.WaitPost(() =>
            {
                trains.TryCaptureInput(train.Comp.Platforms[0], new Vector2(0f, -1f), 0f);
                peak = MathF.Max(peak, xformSys.GetWorldPosition(train.Comp.Platforms[0]).X);
            });
            await server.WaitRunTicks(1);
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(train.Comp.Target, Is.Null, "Manual input overrides the autopilot.");
            var after = xformSys.GetWorldPosition(train.Comp.Platforms[0]).X;
            Assert.That(after, Is.LessThan(peak - 3f), "Reverse throttle must stop the hover and drive it back.");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>A stop the hover is standing on must be drawn under the hover's deck on the client.</summary>
    [Test]
    public async Task StopHiddenUnderHover()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var client = pair.Client;
        var entMan = server.EntMan;
        var mapSys = entMan.System<SharedMapSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();
        var testMap = await pair.CreateTestMap();
        var host = testMap.Grid.Owner;

        EntityUid a = default, b = default;
        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);
            for (var x = -6; x <= 20; x++)
            for (var y = -4; y <= 4; y++)
            {
                mapSys.SetTile(host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            a = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 0.5f, 0.5f));
            b = entMan.SpawnEntity("ArcStop", new EntityCoordinates(host, 16.5f, 0.5f));
            Link(entMan, a, b);
        });
        await pair.RunTicksSync(5);

        await server.WaitPost(() =>
        {
            var cells = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.ArcHover);
            Assert.That(entMan.System<ArcTrainSystem>().TryBuild(a, cells, 1, out var error), Is.True, error);
        });
        await pair.RunTicksSync(30);

        var cA = pair.ToClientUid(a);
        await client.WaitAssertion(() =>
        {
            var sprite = client.EntMan.GetComponent<Robust.Client.GameObjects.SpriteComponent>(cA);
            Assert.That(sprite.DrawDepth, Is.LessThan((int) Content.Shared.DrawDepth.DrawDepth.FloorTiles),
                $"Stop under the hover must be drawn below its deck (depth {sprite.DrawDepth}).");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LinkBetweenGridsIsARope()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var mapSys = entMan.System<SharedMapSystem>();
        var xformSys = entMan.System<SharedTransformSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();
        var testMap = await pair.CreateTestMap();
        var station = testMap.Grid.Owner;

        EntityUid towed = default, a = default, b = default;
        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);
            for (var x = -2; x <= 2; x++)
            for (var y = -2; y <= 2; y++)
            {
                mapSys.SetTile(station, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            // A small dynamic grid 8 tiles east.
            var other = server.MapMan.CreateGridEntity(testMap.MapId);
            towed = other.Owner;
            xformSys.SetWorldPosition(towed, new Vector2(8f, 0f));
            for (var x = 0; x <= 2; x++)
            for (var y = 0; y <= 2; y++)
            {
                mapSys.SetTile(towed, other.Comp, new Vector2i(x, y), plating);
            }

            var physics = entMan.System<SharedPhysicsSystem>();
            var body = entMan.GetComponent<PhysicsComponent>(towed);
            physics.SetBodyType(towed, BodyType.Dynamic, body: body);

            a = entMan.SpawnEntity("ArcStop", new EntityCoordinates(station, 0.5f, 0.5f));
            b = entMan.SpawnEntity("ArcStop", new EntityCoordinates(towed, 0.5f, 0.5f));
            Link(entMan, a, b);
        });
        await server.WaitRunTicks(5);

        float startLength = 0f;
        await server.WaitPost(() =>
        {
            entMan.System<ArcNetworkSystem>().Rebuild();
            Assert.That(entMan.System<ArcNetworkSystem>().HasRope(a, b), Is.True);
            startLength = (xformSys.GetWorldPosition(b) - xformSys.GetWorldPosition(a)).Length();

            // Try to fly away from the station.
            var physics = entMan.System<SharedPhysicsSystem>();
            var body = entMan.GetComponent<PhysicsComponent>(towed);
            physics.SetLinearDamping(towed, body, 0f);
            physics.SetLinearVelocity(towed, new Vector2(6f, 0f), body: body);
        });

        await server.WaitRunTicks(60);

        await server.WaitAssertion(() =>
        {
            var length = (xformSys.GetWorldPosition(b) - xformSys.GetWorldPosition(a)).Length();
            Assert.That(length, Is.LessThan(startLength + 0.5f), "The rope must hold the grids together.");
        });

        await pair.CleanReturnAsync();
    }

    private static Vector2 PlatformCentre(IEntityManager entMan, SharedTransformSystem xformSys, EntityUid platform)
    {
        var grid = entMan.GetComponent<MapGridComponent>(platform);
        return Vector2.Transform(grid.LocalAABB.Center, xformSys.GetWorldMatrix(platform));
    }
}
