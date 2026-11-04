using System.Collections.Generic;
using System.Linq;
using Content.Client._CitadelStation.SubGrid.UI;
using Content.Shared.Containers.ItemSlots;
using Content.Shared._CitadelStation.SubGrid;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._CitadelStation;

/// <summary>
/// Fabricator flow: blueprint is stored on the machine, assembling the starter template with materials
/// spawns a working pad. Also makes sure the client window builds without throwing.
/// </summary>
[TestFixture]
public sealed class SubGridFabricatorTest
{
    [Test]
    public async Task StoreBlueprintAndAssemble()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var client = pair.Client;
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

            // Rotation 0 faces south: the vehicle comes out below the machine; stand in front of it.
            pad = entMan.SpawnEntity("SubGridPad", new EntityCoordinates(host, 0.5f, 6.5f));
            user = entMan.SpawnEntity("MobHuman", new EntityCoordinates(host, 0.5f, 5.5f));

            var steel = entMan.SpawnEntity("SheetSteel", new EntityCoordinates(host, 0.5f, 5.5f));
            var uranium = entMan.SpawnEntity("SheetUranium", new EntityCoordinates(host, 0.5f, 5.5f));
            var padComp = entMan.GetComponent<SubGridPadComponent>(pad);
            Assert.That(slots.TryInsert(pad, padComp.SteelSlotId, steel, user), Is.True);
            Assert.That(slots.TryInsert(pad, padComp.UraniumSlotId, uranium, user), Is.True);
        });

        await server.WaitRunTicks(5);

        var template = SubGridFabricatorConstants.StarterTemplate();

        await server.WaitPost(() =>
        {
            entMan.EventBus.RaiseLocalEvent(pad, new SubGridFabricatorSetBlueprintMessage(template, SubGridVehicleType.Hover) { Actor = user });
            Assert.That(entMan.GetComponent<SubGridPadComponent>(pad).Blueprint, Is.EqualTo(template),
                "Blueprint edits must be stored on the machine.");

            entMan.EventBus.RaiseLocalEvent(pad, new SubGridFabricatorAssembleMessage(template, SubGridVehicleType.Hover) { Actor = user });
        });

        await server.WaitRunTicks(10);

        await server.WaitAssertion(() =>
        {
            var subs = new List<EntityUid>();
            var query = entMan.EntityQueryEnumerator<SubGridComponent, MapGridComponent>();
            while (query.MoveNext(out var uid, out _, out _))
            {
                subs.Add(uid);
            }

            Assert.That(subs, Has.Count.EqualTo(1), "Assembling the starter template must spawn one sub-grid.");
            var grid = entMan.GetComponent<MapGridComponent>(subs[0]);
            Assert.That(mapSys.GetAllTiles(subs[0], grid).Count(), Is.EqualTo(15));

            var hasCore = false;
            var cores = entMan.EntityQueryEnumerator<SubGridAntigravComponent, TransformComponent>();
            while (cores.MoveNext(out _, out _, out var xform))
            {
                if (xform.GridUid == subs[0])
                    hasCore = true;
            }

            Assert.That(hasCore, Is.True, "Assembled pad must carry its antigrav core.");
            Assert.That(entMan.GetComponent<SubGridPadComponent>(pad).Blueprint, Is.EqualTo(template),
                "Design is kept after assembling so the same vehicle can be built again.");
        });

        // Client window builds and lays out without throwing.
        await client.WaitPost(() =>
        {
            var window = new SubGridFabricatorWindow();
            window.OpenCentered();
            window.UpdateState(new SubGridFabricatorBoundUserInterfaceState(template, SubGridVehicleType.Hover, 30, 30, 5, 5));
            window.Close();
        });

        await pair.CleanReturnAsync();
    }
}
