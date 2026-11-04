using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using Content.Shared.Mobs.Components;
using Content.Shared._CitadelStation.SubGrid.Components;
using Content.Shared._CitadelStation.SubGrid.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using System.Numerics;

namespace Content.Server._CitadelStation.SubGrid.Systems;

/// <summary>
/// Server-side access bookkeeping for SubGrids:
/// marks docked ports as boarding points and pushes out mobs left standing on the host under a pad
/// (the pad drove over them).
/// Boarding, leaving and falling off are decided in <see cref="SharedSubGridTraversalGuardSystem"/>
/// so the client predicts them identically — server-only reparent/teleport fixes here used to
/// rubber-band riders on stairs.
/// </summary>
public sealed class SubGridAccessSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedSubGridCollisionSystem _collision = default!;

    private static readonly TimeSpan UnderCheckInterval = TimeSpan.FromSeconds(0.2);
    private TimeSpan _nextUnderCheck;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DockingComponent, MapInitEvent>(OnDockMapInit);
        SubscribeLocalEvent<DockEvent>(OnDocked);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_timing.CurTime < _nextUnderCheck)
            return;

        _nextUnderCheck = _timing.CurTime + UnderCheckInterval;
        EjectUnderwalkers();
    }

    /// <summary>
    /// Mobs parented to the host (or map) while standing on a SubGrid floor tile are under the pad —
    /// push them just outside its footprint. Boarding tiles are exempt (that's how you get on).
    /// </summary>
    private void EjectUnderwalkers()
    {
        var subQuery = EntityQueryEnumerator<SubGridComponent, MapGridComponent, TransformComponent>();
        while (subQuery.MoveNext(out var gridUid, out var sub, out var grid, out var gridXform))
        {
            if (gridXform.MapID == MapId.Nullspace)
                continue;

            var (_, _, worldMatrix, invWorld) = _transform.GetWorldPositionRotationMatrixWithInv(gridXform);
            var localAabb = grid.LocalAABB.Enlarged(0.05f);
            if (localAabb.IsEmpty())
                continue;

            var mobQuery = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
            while (mobQuery.MoveNext(out var mob, out _, out var mobXform))
            {
                if (mobXform.MapID != gridXform.MapID)
                    continue;

                // Aboard (any SubGrid) — not an underwalker.
                if (mobXform.GridUid is { } mobGrid && HasComp<SubGridComponent>(mobGrid))
                    continue;

                // Only mobs standing directly on a grid / the map (not buckled, not in containers).
                if (mobXform.ParentUid != mobXform.GridUid && mobXform.ParentUid != mobXform.MapUid)
                    continue;

                var mobWorld = _transform.GetWorldPosition(mobXform);
                var local = Vector2.Transform(mobWorld, invWorld);
                if (!localAabb.Contains(local))
                    continue;

                var indices = _map.WorldToTile(gridUid, grid, mobWorld);
                if (!_map.TryGetTileRef(gridUid, grid, indices, out var tile) || tile.Tile.IsEmpty)
                    continue;

                if (sub.BoardingTiles.Contains(indices) ||
                    _collision.IsNearBoardingTile(mob, gridUid, out _, out _))
                    continue;

                PushOutOfFootprint(mob, mobXform, localAabb, invWorld, worldMatrix);
            }
        }
    }

    private void PushOutOfFootprint(
        EntityUid mob,
        TransformComponent xform,
        Box2 localAabb,
        Matrix3x2 invWorld,
        Matrix3x2 worldMatrix)
    {
        var worldPos = _transform.GetWorldPosition(xform);
        var local = Vector2.Transform(worldPos, invWorld);

        var dxL = local.X - localAabb.Left;
        var dxR = localAabb.Right - local.X;
        var dyB = local.Y - localAabb.Bottom;
        var dyT = localAabb.Top - local.Y;
        var min = MathF.Min(MathF.Min(dxL, dxR), MathF.Min(dyB, dyT));

        const float margin = 0.12f;
        Vector2 targetLocal;
        if (min == dxL)
            targetLocal = new Vector2(localAabb.Left - margin, local.Y);
        else if (min == dxR)
            targetLocal = new Vector2(localAabb.Right + margin, local.Y);
        else if (min == dyB)
            targetLocal = new Vector2(local.X, localAabb.Bottom - margin);
        else
            targetLocal = new Vector2(local.X, localAabb.Top + margin);

        var targetWorld = Vector2.Transform(targetLocal, worldMatrix);
        _transform.SetWorldPosition(mob, targetWorld);

        if (TryComp(mob, out PhysicsComponent? body))
            _physics.SetLinearVelocity(mob, Vector2.Zero, body: body);

        Log.Debug("SubGrid underwalk pushed {Mob} to {Pos}", ToPrettyString(mob), targetWorld);
    }

    private void OnDockMapInit(EntityUid uid, DockingComponent component, MapInitEvent args)
    {
        var grid = Transform(uid).GridUid;
        if (grid != null && HasComp<SubGridComponent>(grid.Value))
            EnsureComp<SubGridAccessComponent>(uid);
    }

    private void OnDocked(DockEvent args)
    {
        if (!HasComp<SubGridComponent>(args.GridAUid) && !HasComp<SubGridComponent>(args.GridBUid))
            return;

        AddAccessOnGridDocks(args.GridAUid);
        AddAccessOnGridDocks(args.GridBUid);
    }

    private void AddAccessOnGridDocks(EntityUid gridUid)
    {
        var query = EntityQueryEnumerator<DockingComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var dock, out var xform))
        {
            if (xform.GridUid != gridUid || !dock.Docked)
                continue;

            EnsureComp<SubGridAccessComponent>(uid);
        }
    }
}
