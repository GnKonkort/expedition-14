using System.Numerics;
using Content.Server.Gravity;
using Content.Shared.Gravity;
using Content.Shared.Stunnable;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._CitadelStation;

/// <summary>
/// Deterministic SubGrid parenting: board only at stairs, stay on the station elsewhere,
/// leave via stairs without a fall, fall (knockdown) when stepping off an edge.
/// </summary>
[TestFixture]
public sealed class SubGridBoardingTest
{
    [Test]
    public async Task BoardExitAndFall()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var mapSys = entMan.System<SharedMapSystem>();
        var xformSys = entMan.System<SharedTransformSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();

        var testMap = await pair.CreateTestMap();
        var host = testMap.Grid.Owner;
        EntityUid sub = default;
        EntityUid mob = default;

        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);
            for (var x = -3; x <= 5; x++)
            for (var y = -3; y <= 3; y++)
            {
                mapSys.SetTile(host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            var gravity = entMan.EnsureComponent<GravityComponent>(host);
            entMan.System<GravitySystem>().EnableGravity(host, gravity);

            // Pad: x 0..2 on row 0, boarding steps on the west end (0,0).
            var subGrid = server.MapMan.CreateGridEntity(testMap.MapId);
            sub = subGrid.Owner;
            for (var x = 0; x <= 2; x++)
            {
                mapSys.SetTile(sub, subGrid.Comp, new Vector2i(x, 0), plating);
            }

            entMan.AddComponent<SubGridComponent>(sub);
            entMan.SpawnEntity("SubGridStairs", new EntityCoordinates(sub, 0.5f, 0.5f));

            mob = entMan.SpawnEntity("MobHuman", new EntityCoordinates(host, -1.5f, 0.5f));
        });

        await server.WaitRunTicks(10);

        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.GetComponent<SubGridComponent>(sub).BoardingTiles, Does.Contain(new Vector2i(0, 0)));
            Assert.That(entMan.GetComponent<TransformComponent>(mob).ParentUid, Is.EqualTo(host));
            Assert.That(entMan.System<SharedGravitySystem>().IsWeightless(mob), Is.False, "mob weightless on host");

            // Standing on host floor under a non-boarding pad tile: must stay on the station.
            xformSys.SetLocalPosition(mob, new Vector2(1.5f, 0.5f));
            Assert.That(entMan.GetComponent<TransformComponent>(mob).ParentUid, Is.EqualTo(host),
                "Walking under a pad tile that isn't a boarding point must not board.");

            // Step onto the stairs: board.
            xformSys.SetLocalPosition(mob, new Vector2(0.5f, 0.5f));
            Assert.That(entMan.GetComponent<TransformComponent>(mob).ParentUid, Is.EqualTo(sub),
                "Stepping on the boarding stairs must board the pad.");

            // Walk along the pad: still aboard.
            xformSys.SetLocalPosition(mob, new Vector2(2.5f, 0.5f));
            Assert.That(entMan.GetComponent<TransformComponent>(mob).ParentUid, Is.EqualTo(sub));

            // Back to the stairs and off the west side: clean exit, no fall.
            xformSys.SetLocalPosition(mob, new Vector2(0.5f, 0.5f));
            xformSys.SetLocalPosition(mob, new Vector2(-0.5f, 0.5f));
            Assert.That(entMan.GetComponent<TransformComponent>(mob).ParentUid, Is.EqualTo(host),
                "Leaving via the stairs must put the mob back on the station.");
            Assert.That(entMan.HasComponent<KnockedDownComponent>(mob), Is.False,
                "Leaving via the stairs is not a fall.");

            // Board again, then step off the far edge: fall.
            xformSys.SetLocalPosition(mob, new Vector2(0.5f, 0.5f));
            xformSys.SetLocalPosition(mob, new Vector2(2.5f, 0.5f));
            Assert.That(entMan.GetComponent<TransformComponent>(mob).ParentUid, Is.EqualTo(sub));
            xformSys.SetLocalPosition(mob, new Vector2(2.5f, -0.5f));
            Assert.That(entMan.GetComponent<TransformComponent>(mob).ParentUid, Is.EqualTo(host));
            Assert.That(entMan.HasComponent<KnockedDownComponent>(mob), Is.True,
                "Stepping off a pad edge under gravity must knock the mob down.");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// A knocked-down rider must be able to stand up on the pad: boarding barriers and the hull are
    /// phased through by riders and must not count as "no room to stand".
    /// </summary>
    [Test]
    public async Task RiderCanStandUpOnPad()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var mapSys = entMan.System<SharedMapSystem>();
        var stun = entMan.System<SharedStunSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();

        var testMap = await pair.CreateTestMap();
        var host = testMap.Grid.Owner;
        EntityUid sub = default;
        EntityUid mob = default;

        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);
            for (var x = -3; x <= 5; x++)
            for (var y = -3; y <= 3; y++)
            {
                mapSys.SetTile(host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            var gravity = entMan.EnsureComponent<GravityComponent>(host);
            entMan.System<GravitySystem>().EnableGravity(host, gravity);

            var subGrid = server.MapMan.CreateGridEntity(testMap.MapId);
            sub = subGrid.Owner;
            for (var x = 0; x <= 2; x++)
            for (var y = 0; y <= 2; y++)
            {
                mapSys.SetTile(sub, subGrid.Comp, new Vector2i(x, y), plating);
            }

            entMan.AddComponent<SubGridComponent>(sub);
            mob = entMan.SpawnEntity("MobHuman", new EntityCoordinates(sub, 1.5f, 1.5f));
        });

        await server.WaitRunTicks(10);

        await server.WaitPost(() =>
        {
            Assert.That(entMan.GetComponent<TransformComponent>(mob).ParentUid, Is.EqualTo(sub));
            Assert.That(stun.TryKnockdown(mob, TimeSpan.FromSeconds(0.5), true, autoStand: true), Is.True);
        });

        // Knockdown (0.5 s) + stand-up do-after; generous margin.
        await server.WaitRunTicks(150);

        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.HasComponent<KnockedDownComponent>(mob), Is.False,
                "Rider must be able to stand up on the pad (invisible boarding barriers block it).");
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// A rider standing still on the pad must not be shoved around by the pad's own hull fixtures.
    /// </summary>
    [Test]
    public async Task RiderNotPushedByOwnHull()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var mapSys = entMan.System<SharedMapSystem>();
        var xformSys = entMan.System<SharedTransformSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();

        var testMap = await pair.CreateTestMap();
        var host = testMap.Grid.Owner;
        EntityUid sub = default;
        EntityUid mob = default;

        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);
            for (var x = -3; x <= 5; x++)
            for (var y = -3; y <= 3; y++)
            {
                mapSys.SetTile(host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            var gravity = entMan.EnsureComponent<GravityComponent>(host);
            entMan.System<GravitySystem>().EnableGravity(host, gravity);

            var subGrid = server.MapMan.CreateGridEntity(testMap.MapId);
            sub = subGrid.Owner;
            for (var x = 0; x <= 2; x++)
            for (var y = 0; y <= 2; y++)
            {
                mapSys.SetTile(sub, subGrid.Comp, new Vector2i(x, y), plating);
            }

            entMan.AddComponent<SubGridComponent>(sub);
            mob = entMan.SpawnEntity("MobHuman", new EntityCoordinates(sub, 1.3f, 1.6f));
        });

        await server.WaitRunTicks(5);

        Vector2 start = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.GetComponent<TransformComponent>(mob).ParentUid, Is.EqualTo(sub));
            start = entMan.GetComponent<TransformComponent>(mob).LocalPosition;
        });

        await server.WaitRunTicks(60);

        await server.WaitAssertion(() =>
        {
            var xform = entMan.GetComponent<TransformComponent>(mob);
            Assert.That(xform.ParentUid, Is.EqualTo(sub));
            var drift = (xform.LocalPosition - start).Length();
            Assert.That(drift, Is.LessThan(0.01f), $"Rider drifted {drift:F3} tiles while standing still on the pad.");
        });

        await pair.CleanReturnAsync();
    }
}
