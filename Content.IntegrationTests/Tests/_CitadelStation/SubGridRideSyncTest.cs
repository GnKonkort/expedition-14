using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Shared._CitadelStation.SubGrid.Components;
using Content.Shared.Mind;
using Content.Shared.Players;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._CitadelStation;

/// <summary>
/// A player standing on a parked pad that rides a moving host must move smoothly on the client
/// (no per-tick jumps) and stay parented to the pad.
/// </summary>
[TestFixture]
public sealed class SubGridRideSyncTest
{
    [Test]
    public async Task RiderOnMovingHostIsSmooth()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var sEntMan = server.EntMan;
        var cEntMan = client.EntMan;
        var mapSys = sEntMan.System<SharedMapSystem>();
        var tileDefs = server.ResolveDependency<ITileDefinitionManager>();

        var testMap = await pair.CreateTestMap();
        var host = testMap.Grid.Owner;
        EntityUid sub = default;
        EntityUid mob = default;
        EntityUid itemOnPad = default;
        EntityUid itemUnderPad = default;
        var hostVel = new Vector2(4f, 1f);

        var session = server.PlayerMan.Sessions.First();

        await server.WaitPost(() =>
        {
            var plating = new Tile(tileDefs["Plating"].TileId);
            for (var x = -4; x <= 6; x++)
            for (var y = -3; y <= 4; y++)
            {
                mapSys.SetTile(host, testMap.Grid.Comp, new Vector2i(x, y), plating);
            }

            var subGrid = server.MapMan.CreateGridEntity(testMap.MapId);
            sub = subGrid.Owner;
            for (var x = 0; x <= 2; x++)
            for (var y = 0; y <= 2; y++)
            {
                mapSys.SetTile(sub, subGrid.Comp, new Vector2i(x, y), plating);
            }

            sEntMan.AddComponent<SubGridComponent>(sub);

            sEntMan.System<SharedMindSystem>().WipeMind(session.ContentData()?.Mind);
            mob = sEntMan.SpawnEntity("MobHuman", new EntityCoordinates(sub, 1.5f, 1.5f));
            server.PlayerMan.SetAttachedEntity(session, mob);

            itemOnPad = sEntMan.SpawnEntity("Crowbar", new EntityCoordinates(sub, 0.5f, 0.5f));
            itemUnderPad = sEntMan.SpawnEntity("Crowbar", new EntityCoordinates(host, 2.5f, 2.5f));
            // Spawn-time traversal may pick either grid here; put it on the host explicitly
            // (with traversal off, or the reparent itself re-runs the random pick).
            sEntMan.GetComponent<TransformComponent>(itemUnderPad).GridTraversal = false;
            sEntMan.System<SharedTransformSystem>().SetParent(itemUnderPad, host);
        });

        await pair.RunTicksSync(20);

        // Start the host moving.
        await server.WaitPost(() =>
        {
            var physics = sEntMan.System<SharedPhysicsSystem>();
            var body = sEntMan.GetComponent<PhysicsComponent>(host);
            physics.SetBodyType(host, BodyType.Dynamic, body: body);
            physics.SetLinearDamping(host, body, 0f);
            physics.SetAngularDamping(host, body, 0f);
            physics.SetLinearVelocity(host, hostVel, body: body);
        });

        await pair.RunTicksSync(20);

        var cMob = pair.ToClientUid(mob);
        var cSub = pair.ToClientUid(sub);
        var cXformSys = cEntMan.System<SharedTransformSystem>();
        var sXformSys = sEntMan.System<SharedTransformSystem>();

        var clientPos = new List<Vector2>();
        var serverPos = new List<Vector2>();
        var clientParentOk = true;

        for (var i = 0; i < 60; i++)
        {
            await pair.RunTicksSync(1);
            await client.WaitPost(() =>
            {
                var xform = cEntMan.GetComponent<TransformComponent>(cMob);
                if (xform.ParentUid != cSub)
                    clientParentOk = false;
                clientPos.Add(cXformSys.GetWorldPosition(xform));
            });
            await server.WaitPost(() =>
            {
                serverPos.Add(sXformSys.GetWorldPosition(mob));
            });
        }

        // Per-tick displacement should be (nearly) constant: host velocity * dt.
        var cDeltas = clientPos.Zip(clientPos.Skip(1), (a, b) => (b - a).Length()).ToList();
        var sDeltas = serverPos.Zip(serverPos.Skip(1), (a, b) => (b - a).Length()).ToList();
        var expected = hostVel.Length() / 30f;

        TestContext.Out.WriteLine($"expected step {expected:F4}");
        TestContext.Out.WriteLine("client steps: " + string.Join(" ", cDeltas.Select(d => d.ToString("F3"))));
        TestContext.Out.WriteLine("server steps: " + string.Join(" ", sDeltas.Select(d => d.ToString("F3"))));

        await server.WaitAssertion(() =>
        {
            // Brake / speed caps must see the pad as stopped relative to its host, not moving with it.
            var body = sEntMan.GetComponent<PhysicsComponent>(sub);
            var hostBody = sEntMan.GetComponent<PhysicsComponent>(host);
            Assert.That((body.LinearVelocity - hostBody.LinearVelocity).Length(), Is.LessThan(0.05f),
                "Parked pad must move with its host.");
            var (refLinear, refAngular) = sEntMan.System<Content.Server.Physics.Controllers.MoverController>()
                .GetPilotReferenceVelocity(sub, body);
            Assert.That(refLinear.Length(), Is.LessThan(0.05f),
                "Pilot reference velocity of a pad parked on a moving host must be ~0 (host-relative).");
            Assert.That(MathF.Abs(refAngular), Is.LessThan(0.01f));

            Assert.That(sEntMan.GetComponent<TransformComponent>(itemOnPad).ParentUid, Is.EqualTo(sub),
                "Item lying on the pad must stay on the pad while the host moves.");
            Assert.That(sEntMan.GetComponent<TransformComponent>(itemUnderPad).ParentUid, Is.EqualTo(host),
                "Item on the host under the pad must stay on the host.");
        });

        Assert.Multiple(() =>
        {
            Assert.That(clientParentOk, Is.True, "Client lost the rider's pad parent while the host moved.");
            Assert.That(sDeltas.Max(), Is.LessThan(expected * 1.5f), "Server rider jumped.");
            Assert.That(sDeltas.Min(), Is.GreaterThan(expected * 0.5f), "Server rider stalled.");
            Assert.That(cDeltas.Max(), Is.LessThan(expected * 1.5f), "Client rider jumped.");
            Assert.That(cDeltas.Min(), Is.GreaterThan(expected * 0.5f), "Client rider stalled.");
        });

        await pair.CleanReturnAsync();
    }
}
