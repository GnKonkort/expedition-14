using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._CitadelStation.SubGrid.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared._CitadelStation.SubGrid;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._CitadelStation;

/// <summary>
/// A vehicle is held together by its core: without one it cannot drive and falls apart tile by tile,
/// breaking what is mounted on it. A broken core won't engage. A moving host doesn't block unlocking.
/// </summary>
[TestFixture]
public sealed class SubGridIntegrityTest
{
    private static async Task<(EntityUid Host, EntityUid Sub)> BuildCar(Pair.TestPair pair)
    {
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

        await server.WaitPost(() =>
        {
            var car = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.Car);
            entMan.EventBus.RaiseLocalEvent(pad, new SubGridFabricatorAssembleMessage(car, SubGridVehicleType.Car) { Actor = user });
        });
        await server.WaitRunTicks(5);

        EntityUid sub = default;
        await server.WaitPost(() =>
        {
            var q = entMan.EntityQueryEnumerator<SubGridComponent>();
            while (q.MoveNext(out var uid, out _))
                sub = uid;
            entMan.DeleteEntity(user);
            entMan.DeleteEntity(pad);
        });
        Assert.That(sub, Is.Not.EqualTo(EntityUid.Invalid));
        return (host, sub);
    }

    [Test]
    public async Task NoCoreMeansNoDriveAndDecay()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var (_, sub) = await BuildCar(pair);
        var antigrav = entMan.System<SubGridAntigravSystem>();
        var mapSys = entMan.System<SharedMapSystem>();

        var startTiles = 0;
        await server.WaitPost(() =>
        {
            Assert.That(antigrav.TryFindAntigrav(sub, out var core), Is.True);
            antigrav.SetEnabled(core, true);
            Assert.That(entMan.GetComponent<SubGridComponent>(sub).DriveEnabled, Is.True);
            startTiles = mapSys.GetAllTiles(sub, entMan.GetComponent<MapGridComponent>(sub)).Count();

            // Rip the core out.
            entMan.DeleteEntity(core.Owner);
        });

        await server.WaitRunTicks(15);
        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.GetComponent<SubGridComponent>(sub).DriveEnabled, Is.False, "No core: no drive.");
            Assert.That(mapSys.GetAllTiles(sub, entMan.GetComponent<MapGridComponent>(sub)).Count(), Is.EqualTo(startTiles),
                "Grace period: nothing falls off immediately.");
        });

        // Past the grace period: it comes apart, and never splits into a second grid.
        var subGridCount = 0;
        var seenFewer = false;
        for (var i = 0; i < 40 && !entMan.Deleted(sub); i++)
        {
            await server.WaitRunTicks(30);
            await server.WaitPost(() =>
            {
                subGridCount = 0;
                var q = entMan.EntityQueryEnumerator<MapGridComponent>();
                while (q.MoveNext(out var uid, out _))
                {
                    if (uid != sub && entMan.HasComponent<SubGridComponent>(uid))
                        subGridCount++;
                }

                if (!entMan.Deleted(sub) &&
                    mapSys.GetAllTiles(sub, entMan.GetComponent<MapGridComponent>(sub)).Count() < startTiles)
                    seenFewer = true;
            });
            Assert.That(subGridCount, Is.Zero, "Decay must not split the pad into pieces.");
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(seenFewer, Is.True, "Tiles must fall off without a core.");
            Assert.That(entMan.Deleted(sub) || entMan.IsQueuedForDeletion(sub), Is.True,
                "Eventually the whole pad is gone.");

            var wheels = entMan.EntityQueryEnumerator<SubGridWheelComponent>();
            Assert.That(wheels.MoveNext(out _, out _), Is.False, "Mounted parts break with their tiles.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BrokenCoreWontEngage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var (_, sub) = await BuildCar(pair);
        var antigrav = entMan.System<SubGridAntigravSystem>();

        await server.WaitAssertion(() =>
        {
            Assert.That(antigrav.TryFindAntigrav(sub, out var core), Is.True);
            core.Comp.Broken = true;
            antigrav.SetEnabled(core, true);
            Assert.That(entMan.GetComponent<SubGridComponent>(sub).DriveEnabled, Is.False);
            Assert.That(entMan.System<SubGridDecaySystem>().IsSupported(sub), Is.False,
                "A broken core doesn't hold the pad together either.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CanUnlockWhileHostMoves()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var (host, sub) = await BuildCar(pair);
        var antigrav = entMan.System<SubGridAntigravSystem>();

        await server.WaitPost(() =>
        {
            var physics = entMan.System<SharedPhysicsSystem>();
            var body = entMan.GetComponent<PhysicsComponent>(host);
            physics.SetBodyType(host, BodyType.Dynamic, body: body);
            physics.SetLinearDamping(host, body, 0f);
            physics.SetLinearVelocity(host, new Vector2(3f, 0f), body: body);
        });
        await server.WaitRunTicks(10);

        await server.WaitAssertion(() =>
        {
            Assert.That(antigrav.TryFindAntigrav(sub, out var core), Is.True);
            antigrav.SetEnabled(core, true);
            Assert.That(entMan.GetComponent<SubGridComponent>(sub).DriveEnabled, Is.True,
                "A moving host must not prevent unlocking the drive.");
        });

        await pair.CleanReturnAsync();
    }
}
