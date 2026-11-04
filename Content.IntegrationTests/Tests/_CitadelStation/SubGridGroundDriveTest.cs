using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._CitadelStation.SubGrid.Systems;
using Content.Server.Gravity;
using Content.Server.Shuttles.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Gravity;
using Content.Shared._CitadelStation.SubGrid;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._CitadelStation;

/// <summary>
/// Ground handling: tanks pivot on the spot, cars must roll to turn (and turn their wheels first);
/// without gravity there is no traction and no yaw without a gyroscope.
/// </summary>
[TestFixture]
public sealed class SubGridGroundDriveTest
{
    private sealed class Rig
    {
        public EntityUid Host;
        public EntityUid Sub;
    }

    private static async Task<Rig> Build(Pair.TestPair pair, SubGridVehicleType type, bool gravity)
    {
        var server = pair.Server;
        var entMan = server.EntMan;
        var mapSys = entMan.System<SharedMapSystem>();
        var slots = entMan.System<ItemSlotsSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();
        var testMap = await pair.CreateTestMap();
        var rig = new Rig { Host = testMap.Grid.Owner };
        EntityUid pad = default;
        EntityUid user = default;

        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);
            for (var x = -20; x <= 20; x++)
            for (var y = -30; y <= 8; y++)
            {
                mapSys.SetTile(rig.Host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            if (gravity)
            {
                var grav = entMan.EnsureComponent<GravityComponent>(rig.Host);
                entMan.System<GravitySystem>().EnableGravity(rig.Host, grav);
            }

            pad = entMan.SpawnEntity("SubGridPad", new EntityCoordinates(rig.Host, 0.5f, 6.5f));
            user = entMan.SpawnEntity("MobHuman", new EntityCoordinates(rig.Host, 0.5f, 5.5f));
            var padComp = entMan.GetComponent<SubGridPadComponent>(pad);
            slots.TryInsert(pad, padComp.SteelSlotId, entMan.SpawnEntity("SheetSteel", new EntityCoordinates(rig.Host, 0.5f, 5.5f)), user);
            slots.TryInsert(pad, padComp.UraniumSlotId, entMan.SpawnEntity("SheetUranium", new EntityCoordinates(rig.Host, 0.5f, 5.5f)), user);
        });

        await server.WaitRunTicks(5);
        await server.WaitPost(() =>
        {
            var template = SubGridFabricatorConstants.StarterTemplate(type);
            entMan.EventBus.RaiseLocalEvent(pad, new SubGridFabricatorAssembleMessage(template, type) { Actor = user });
        });
        await server.WaitRunTicks(10);

        await server.WaitPost(() =>
        {
            var q = entMan.EntityQueryEnumerator<SubGridComponent>();
            while (q.MoveNext(out var uid, out _))
            {
                rig.Sub = uid;
            }

            var antigrav = entMan.System<SubGridAntigravSystem>();
            Assert.That(antigrav.TryFindAntigrav(rig.Sub, out var core), Is.True);
            antigrav.SetEnabled(core, true);

            // Clear the area: a pivoting hull sweeps a circle and would bump into them.
            entMan.DeleteEntity(user);
            entMan.DeleteEntity(pad);
        });

        // Let gravity mirroring (0.25 s) and host attach settle.
        await server.WaitRunTicks(20);
        return rig;
    }

    /// <summary>Feed console input for <paramref name="ticks"/> ticks (as MoverController would).</summary>
    private static async Task Drive(Pair.TestPair pair, Rig rig, float throttle, float steer, int ticks)
    {
        var drive = pair.Server.EntMan.System<SubGridDriveController>();
        for (var i = 0; i < ticks; i++)
        {
            await pair.Server.WaitPost(() =>
                drive.TryCaptureGroundInput(rig.Sub, new Vector2(steer, throttle), 0f, 0f));
            await pair.Server.WaitRunTicks(1);
        }
    }

    [Test]
    public async Task TankPivotsOnTheSpot()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Build(pair, SubGridVehicleType.Tank, gravity: true);
        var entMan = pair.Server.EntMan;

        Vector2 startCentre = default;
        Angle startRot = default;
        // Hull centre in host space: the point a tank must turn about.
        Vector2 Centre(SubGridComponent sub) =>
            sub.HostLocalPosition + sub.HostLocalRotation.RotateVec(entMan.GetComponent<MapGridComponent>(rig.Sub).LocalAABB.Center);

        await pair.Server.WaitPost(() =>
        {
            var sub = entMan.GetComponent<SubGridComponent>(rig.Sub);
            Assert.That(sub.Grounded, Is.True, "Tank on a station with gravity must be grounded.");
            Assert.That(entMan.GetComponent<GravityComponent>(rig.Sub).Enabled, Is.True);
            startCentre = Centre(sub);
            startRot = sub.HostLocalRotation;
        });

        await Drive(pair, rig, throttle: 0f, steer: 1f, ticks: 45);

        await pair.Server.WaitAssertion(() =>
        {
            var sub = entMan.GetComponent<SubGridComponent>(rig.Sub);
            var turned = Math.Abs((sub.HostLocalRotation - startRot).Reduced().Theta);
            Assert.That(turned, Is.GreaterThan(0.6), "Tank must turn on the spot with steering only.");
            Assert.That((Centre(sub) - startCentre).Length(), Is.LessThan(0.15f),
                "A tank turns about its own centre, it must not swing around a corner like a car.");
            Assert.That(sub.HostLocalRotation.Theta - startRot.Theta, Is.LessThan(0),
                "Steering right turns clockwise.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CarMustRollToTurn()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Build(pair, SubGridVehicleType.Car, gravity: true);
        var entMan = pair.Server.EntMan;

        Angle startRot = default;
        await pair.Server.WaitPost(() =>
        {
            var sub = entMan.GetComponent<SubGridComponent>(rig.Sub);
            Assert.That(sub.Grounded, Is.True);
            startRot = sub.HostLocalRotation;
        });

        // Standing still: wheels turn, the car doesn't.
        await Drive(pair, rig, throttle: 0f, steer: 1f, ticks: 20);
        await pair.Server.WaitAssertion(() =>
        {
            var sub = entMan.GetComponent<SubGridComponent>(rig.Sub);
            Assert.That(Math.Abs((sub.HostLocalRotation - startRot).Reduced().Theta), Is.LessThan(0.02),
                "A car cannot turn while standing still.");
            Assert.That(sub.SteerAngle, Is.GreaterThan(SubGridDriveController.CarMaxSteer * 0.9f),
                "Wheels should be turned towards the input by now.");

            // Front wheels show it, rear wheels don't.
            var steers = new List<float>();
            var q = entMan.EntityQueryEnumerator<SubGridWheelComponent, TransformComponent>();
            while (q.MoveNext(out _, out var wheel, out var xform))
            {
                if (xform.GridUid == rig.Sub)
                    steers.Add(wheel.Steer);
            }

            Assert.That(steers.Count(s => Math.Abs(s) > 0.3f), Is.EqualTo(2), "Two front wheels steer.");
            Assert.That(steers.Count(s => Math.Abs(s) < 0.01f), Is.EqualTo(2), "Two rear wheels stay straight.");
        });

        // Roll forward with the wheels turned: now it turns, clockwise for right steer.
        await Drive(pair, rig, throttle: 1f, steer: 1f, ticks: 60);
        await pair.Server.WaitAssertion(() =>
        {
            var sub = entMan.GetComponent<SubGridComponent>(rig.Sub);
            var turned = (sub.HostLocalRotation - startRot).Reduced().Theta;
            Assert.That(turned, Is.LessThan(-0.3), "Rolling with right steer must turn the car right.");
        });

        // Coasting with no input slows it down.
        float before = 0f;
        await pair.Server.WaitPost(() => before = entMan.GetComponent<SubGridComponent>(rig.Sub).RelativeLinearVelocity.Length());
        await Drive(pair, rig, throttle: 0f, steer: 0f, ticks: 15);
        await pair.Server.WaitAssertion(() =>
        {
            var after = entMan.GetComponent<SubGridComponent>(rig.Sub).RelativeLinearVelocity.Length();
            Assert.That(after, Is.LessThan(before), "Car coasts down without throttle.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NoGravityNoTractionNoYawWithoutGyro()
    {
        await using var pair = await PoolManager.GetServerClient();
        var rig = await Build(pair, SubGridVehicleType.Car, gravity: false);
        var entMan = pair.Server.EntMan;

        await pair.Server.WaitAssertion(() =>
        {
            var sub = entMan.GetComponent<SubGridComponent>(rig.Sub);
            var shuttle = entMan.GetComponent<ShuttleComponent>(rig.Sub);
            Assert.That(sub.HostGrid, Is.EqualTo(rig.Host));
            Assert.That(sub.Grounded, Is.False, "No gravity under the car: no ground contact.");
            Assert.That(shuttle.LinearThrust.Max(), Is.LessThan(0.01f), "Wheels have no traction without gravity.");
            Assert.That(shuttle.AngularThrust, Is.Zero, "No gyroscope: no yaw without gravity.");

            // Ground input is not captured: normal shuttle piloting applies.
            var drive = entMan.System<SubGridDriveController>();
            Assert.That(drive.TryCaptureGroundInput(rig.Sub, Vector2.UnitY, 0f, 0f), Is.False);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task VehiclesBlockEachOther()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var mapSys = entMan.System<SharedMapSystem>();
        var xformSys = entMan.System<SharedTransformSystem>();
        var slots = entMan.System<ItemSlotsSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();
        var testMap = await pair.CreateTestMap();
        var host = testMap.Grid.Owner;
        EntityUid pad = default;
        EntityUid user = default;

        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);
            for (var x = -12; x <= 12; x++)
            for (var y = -8; y <= 20; y++)
            {
                mapSys.SetTile(host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            var grav = entMan.EnsureComponent<GravityComponent>(host);
            entMan.System<GravitySystem>().EnableGravity(host, grav);

            pad = entMan.SpawnEntity("SubGridPad", new EntityCoordinates(host, 0.5f, 6.5f));
            user = entMan.SpawnEntity("MobHuman", new EntityCoordinates(host, 0.5f, 5.5f));
            var padComp = entMan.GetComponent<SubGridPadComponent>(pad);
            slots.TryInsert(pad, padComp.SteelSlotId, entMan.SpawnEntity("SheetSteel", new EntityCoordinates(host, 0.5f, 5.5f)), user);
            slots.TryInsert(pad, padComp.UraniumSlotId, entMan.SpawnEntity("SheetUranium", new EntityCoordinates(host, 0.5f, 5.5f)), user);
        });
        await server.WaitRunTicks(5);

        // Mover: a car built south of the machine.
        var car = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.Car);
        await server.WaitPost(() =>
            entMan.EventBus.RaiseLocalEvent(pad, new SubGridFabricatorAssembleMessage(car, SubGridVehicleType.Car) { Actor = user }));
        await server.WaitRunTicks(5);

        var subs = new List<EntityUid>();
        await server.WaitPost(() =>
        {
            var q = entMan.EntityQueryEnumerator<SubGridComponent>();
            while (q.MoveNext(out var uid, out _))
                subs.Add(uid);
        });
        Assert.That(subs, Has.Count.EqualTo(1));
        var mover = subs[0];

        // Obstacle: a parked tank built north of the machine (turn it around, stand on that side).
        await server.WaitPost(() =>
        {
            xformSys.SetLocalRotation(pad, Angle.FromDegrees(180));
            xformSys.SetCoordinates(user, new EntityCoordinates(host, 0.5f, 7.5f));
            var tank = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.Tank);
            entMan.EventBus.RaiseLocalEvent(pad, new SubGridFabricatorAssembleMessage(tank, SubGridVehicleType.Tank) { Actor = user });
            // Out of the way of the car's path.
            entMan.DeleteEntity(pad);
        });
        await server.WaitRunTicks(5);

        EntityUid obstacle = default;
        await server.WaitPost(() =>
        {
            var q = entMan.EntityQueryEnumerator<SubGridComponent>();
            while (q.MoveNext(out var uid, out _))
            {
                if (uid != mover)
                    obstacle = uid;
            }

            Assert.That(obstacle, Is.Not.EqualTo(EntityUid.Invalid), "Second vehicle was not assembled.");
            var antigrav = entMan.System<SubGridAntigravSystem>();
            Assert.That(antigrav.TryFindAntigrav(mover, out var core), Is.True);
            antigrav.SetEnabled(core, true);
        });
        await server.WaitRunTicks(20);

        // Drive the car north (forward) straight into the parked tank.
        var rig = new Rig { Host = host, Sub = mover };
        await Drive(pair, rig, throttle: 1f, steer: 0f, ticks: 120);

        await server.WaitAssertion(() =>
        {
            var moverGrid = entMan.GetComponent<MapGridComponent>(mover);
            var obstacleGrid = entMan.GetComponent<MapGridComponent>(obstacle);
            var moverMat = xformSys.GetWorldMatrix(mover);
            var overlapping = 0;
            foreach (var tile in mapSys.GetAllTiles(mover, moverGrid))
            {
                var centre = System.Numerics.Vector2.Transform(
                    new Vector2(tile.GridIndices.X + 0.5f, tile.GridIndices.Y + 0.5f), moverMat);
                var idx = mapSys.WorldToTile(obstacle, obstacleGrid, centre);
                if (mapSys.TryGetTileRef(obstacle, obstacleGrid, idx, out var hit) && !hit.Tile.IsEmpty)
                    overlapping++;
            }

            Assert.That(overlapping, Is.Zero, "A vehicle must stop against another vehicle, not drive through it.");

            var moved = entMan.GetComponent<SubGridComponent>(mover).HostLocalPosition;
            Assert.That(moved.Y, Is.GreaterThan(-3f), "The car should have actually driven up to the tank.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public void LongitudinalModel()
    {
        const float dt = 1f / 30f;
        // Throttle accelerates up to the cap, not past it.
        var v = 0f;
        for (var i = 0; i < 300; i++)
        {
            v = SubGridDriveController.Longitudinal(v, 1f, 0f, 9f, 3.6f, 5f, 1.5f, 12f, dt);
        }

        Assert.That(v, Is.EqualTo(9f).Within(0.001f));

        // Reverse is capped lower.
        v = 0f;
        for (var i = 0; i < 300; i++)
        {
            v = SubGridDriveController.Longitudinal(v, -1f, 0f, 9f, 3.6f, 5f, 1.5f, 12f, dt);
        }

        Assert.That(v, Is.EqualTo(-3.6f).Within(0.001f));

        // Brake stops faster than coasting.
        var braked = SubGridDriveController.Longitudinal(9f, 0f, 1f, 9f, 3.6f, 5f, 1.5f, 12f, dt);
        var coasted = SubGridDriveController.Longitudinal(9f, 0f, 0f, 9f, 3.6f, 5f, 1.5f, 12f, dt);
        Assert.That(braked, Is.LessThan(coasted));
    }
}
