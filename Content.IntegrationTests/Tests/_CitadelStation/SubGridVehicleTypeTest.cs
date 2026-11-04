using System.Collections.Generic;
using System.Linq;
using Content.Server._CitadelStation.SubGrid.Systems;
using Content.Server.Shuttles.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared._CitadelStation.SubGrid;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._CitadelStation;

/// <summary>
/// Each vehicle type assembles with the right parts and, parked on a station with the drive on,
/// gets the expected propulsion from <see cref="SubGridDriveController"/>.
/// </summary>
[TestFixture]
public sealed class SubGridVehicleTypeTest
{
    [TestCase(SubGridVehicleType.Car)]
    [TestCase(SubGridVehicleType.Tank)]
    [TestCase(SubGridVehicleType.Fighter)]
    [TestCase(SubGridVehicleType.Hover)]
    public async Task AssembleAndDrive(SubGridVehicleType type)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var mapSys = entMan.System<SharedMapSystem>();
        var slots = entMan.System<ItemSlotsSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();

        var testMap = await pair.CreateTestMap();
        var host = testMap.Grid.Owner;
        EntityUid pad = default;
        EntityUid user = default;

        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);
            for (var x = -8; x <= 8; x++)
            for (var y = -14; y <= 8; y++)
            {
                mapSys.SetTile(host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            pad = entMan.SpawnEntity("SubGridPad", new EntityCoordinates(host, 0.5f, 6.5f));
            user = entMan.SpawnEntity("MobHuman", new EntityCoordinates(host, 0.5f, 5.5f));
            var padComp = entMan.GetComponent<SubGridPadComponent>(pad);
            slots.TryInsert(pad, padComp.SteelSlotId, entMan.SpawnEntity("SheetSteel", new EntityCoordinates(host, 0.5f, 5.5f)), user);
            slots.TryInsert(pad, padComp.UraniumSlotId, entMan.SpawnEntity("SheetUranium", new EntityCoordinates(host, 0.5f, 5.5f)), user);
        });

        await server.WaitRunTicks(5);

        var template = SubGridFabricatorConstants.StarterTemplate(type);
        await server.WaitPost(() =>
        {
            entMan.EventBus.RaiseLocalEvent(pad, new SubGridFabricatorAssembleMessage(template, type) { Actor = user });
        });

        await server.WaitRunTicks(10);

        EntityUid sub = default;
        await server.WaitPost(() =>
        {
            var query = entMan.EntityQueryEnumerator<SubGridComponent, MapGridComponent>();
            while (query.MoveNext(out var uid, out _, out _))
            {
                sub = uid;
            }

            Assert.That(sub, Is.Not.EqualTo(EntityUid.Invalid), "Vehicle was not assembled.");
            Assert.That(entMan.GetComponent<SubGridComponent>(sub).Mode, Is.EqualTo(SubGridVehicleTypes.ModeFor(type)));

            var antigrav = entMan.System<SubGridAntigravSystem>();
            Assert.That(antigrav.TryFindAntigrav(sub, out var core), Is.True);
            Assert.That(core.Comp.Mode, Is.EqualTo(SubGridVehicleTypes.ModeFor(type)));
            antigrav.SetEnabled(core, true);
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            int Count<T>() where T : IComponent
            {
                var n = 0;
                var q = entMan.EntityQueryEnumerator<T, TransformComponent>();
                while (q.MoveNext(out _, out _, out var xform))
                {
                    if (xform.GridUid == sub)
                        n++;
                }

                return n;
            }

            var wheels = Count<SubGridWheelComponent>();
            var tracks = Count<SubGridTrackComponent>();
            var subComp = entMan.GetComponent<SubGridComponent>(sub);
            var shuttle = entMan.GetComponent<ShuttleComponent>(sub);

            Assert.That(subComp.HostGrid, Is.EqualTo(host), "Vehicle should ride the station it was built on.");
            Assert.That(subComp.DriveEnabled, Is.True);

            switch (type)
            {
                case SubGridVehicleType.Car:
                    Assert.That(wheels, Is.EqualTo(4));
                    Assert.That(tracks, Is.Zero);
                    Assert.That(subComp.EffectiveMode, Is.EqualTo(SubGridMovementMode.Car));
                    // This test station has no gravity: wheels have no traction (ground driving is
                    // covered by SubGridGroundDriveTest).
                    Assert.That(subComp.Grounded, Is.False);
                    Assert.That(shuttle.LinearThrust.Max(), Is.LessThan(0.01f));
                    break;
                case SubGridVehicleType.Tank:
                    Assert.That(wheels, Is.Zero);
                    Assert.That(tracks, Is.EqualTo(10), "3-wide tank, 5 rows: a track segment on each side of every row.");
                    Assert.That(subComp.Grounded, Is.False);
                    Assert.That(shuttle.LinearThrust.Max(), Is.LessThan(0.01f));
                    break;
                case SubGridVehicleType.Fighter:
                    Assert.That(wheels + tracks, Is.Zero);
                    // On a grid: fighter is capped low (12 tiles = no size penalty).
                    Assert.That(shuttle.BaseMaxLinearVelocity, Is.EqualTo(
                        SubGridDriveController.FighterSpaceMaxSpeed * SubGridDriveController.FighterGridSpeedMul).Within(0.01f));
                    break;
                case SubGridVehicleType.Hover:
                    Assert.That(wheels + tracks, Is.Zero);
                    Assert.That(shuttle.BaseMaxLinearVelocity, Is.EqualTo(
                        SubGridDriveController.BaseMaxSpeed * SubGridDriveController.HoverMul).Within(0.01f));
                    // Twice what its thrusters alone give.
                    var raw = shuttle.LinearThrusters[0].Sum(t => entMan.GetComponent<ThrusterComponent>(t).Thrust);
                    Assert.That(shuttle.LinearThrust[0], Is.EqualTo(raw * SubGridDriveController.HoverMul).Within(0.01f));
                    break;
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public void FlyingOnlyInOpenSpace()
    {
        var sub = new SubGridComponent { Mode = SubGridMovementMode.Car, Flying = true, HostGrid = null };
        Assert.That(SubGridDriveController.GetEffectiveMode(sub), Is.EqualTo(SubGridMovementMode.Hover),
            "Flying car in open space handles like a hover tank.");

        sub.HostGrid = new EntityUid(1234);
        Assert.That(SubGridDriveController.GetEffectiveMode(sub), Is.EqualTo(SubGridMovementMode.Car),
            "Over a grid a flying car still drives.");

        var fighter = new SubGridComponent { Mode = SubGridMovementMode.Fighter, Flying = true };
        Assert.That(SubGridDriveController.GetEffectiveMode(fighter), Is.EqualTo(SubGridMovementMode.Fighter));
    }

    [Test]
    public void WheelFactorScalesWithSize()
    {
        Assert.That(SubGridDriveController.WheelFactor(4, 15), Is.EqualTo(1f));
        Assert.That(SubGridDriveController.WheelFactor(4, 40), Is.EqualTo(0.4f).Within(0.001f));
        Assert.That(SubGridDriveController.WheelFactor(0, 10), Is.Zero);
    }
}
