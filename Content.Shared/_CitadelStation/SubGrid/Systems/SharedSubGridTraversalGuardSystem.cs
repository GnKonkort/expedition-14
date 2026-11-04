using System.Numerics;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Gravity;
using Content.Shared.Mobs.Components;
using Content.Shared.Stunnable;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Shared._CitadelStation.SubGrid.Systems;

/// <summary>
/// Deterministic, predicted grid parenting for mobs around SubGrids.
/// <para>
/// The engine's <see cref="SharedGridTraversalSystem"/> picks whichever grid its broadphase query returns
/// first where a SubGrid overlaps its host. That order differs between client and server, so the client
/// predicted "host" while the server chose "pad" (or vice versa) on stairs and the rider rubber-banded.
/// Near a SubGrid we turn engine traversal off and decide the parent here with the same rules on both
/// sides:
/// </para>
/// <list type="number">
/// <item>Aboard a SubGrid and over its floor → stay on it.</item>
/// <item>Not aboard, over a SubGrid boarding tile (stairs / docked port), or weightless over its floor → board it.</item>
/// <item>Not aboard, over other SubGrid floor → stay where you are (boarding barriers stop you anyway).</item>
/// <item>Off any SubGrid floor → the real grid under you (current host first), else the map.
/// Leaving a pad anywhere but next to a boarding tile under gravity is a fall: knockdown (+ bruise on server).</item>
/// </list>
/// </summary>
public sealed class SharedSubGridTraversalGuardSystem : EntitySystem
{
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IMapManager _mapManager = default!;
    [Dependency] private readonly SharedGravitySystem _gravity = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;

    public static readonly TimeSpan FallStun = TimeSpan.FromSeconds(2);
    private const float FallDamage = 8f;

    /// <summary>Half-size of the box used to find grids around a mob.</summary>
    private const float ProbeRange = 1.5f;

    private static readonly Vector2i[] Neighbours =
    {
        new(0, 1), new(0, -1), new(1, 0), new(-1, 0),
    };

    private EntityQuery<SubGridComponent> _subQuery;
    private EntityQuery<MapGridComponent> _gridQuery;
    private EntityQuery<PhysicsComponent> _physicsQuery;
    private List<Entity<MapGridComponent>> _grids = new();
    private EntityUid _reparenting;

    public override void Initialize()
    {
        base.Initialize();
        _subQuery = GetEntityQuery<SubGridComponent>();
        _gridQuery = GetEntityQuery<MapGridComponent>();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();

        SubscribeLocalEvent<MobStateComponent, MoveEvent>(OnMobMove);
    }

    /// <summary>
    /// Own movement: runs before engine traversal for the same move, so the flag we set here wins.
    /// </summary>
    private void OnMobMove(Entity<MobStateComponent> ent, ref MoveEvent args)
    {
        if (_reparenting == ent.Owner)
            return;

        Evaluate(ent.Owner, args.Component);
    }

    /// <summary>
    /// Pads and hosts moving under a standing mob trigger engine traversal without a mob MoveEvent —
    /// keep the flag (and parent) right every tick too.
    /// </summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            Evaluate(uid, xform);
        }

        // Items are not predicted — the server alone keeps their parent stable.
        if (_net.IsServer)
            GuardLooseEntities();
    }

    private readonly HashSet<EntityUid> _frozenLoose = new();
    private readonly HashSet<EntityUid> _frozenNow = new();
    private readonly HashSet<EntityUid> _looseBuffer = new();

    /// <summary>
    /// A moving pad or host makes the engine re-run traversal for every loose entity in its AABB, and
    /// where pad and host overlap it picks either grid at random — items on the pad got dropped onto the
    /// host (left behind while it moves) and items on the host got scooped onto the pad. Freeze traversal
    /// for loose entities over SubGrid floor; release it once they are off it (thrown off the edge etc.).
    /// </summary>
    private void GuardLooseEntities()
    {
        _frozenNow.Clear();

        var subs = EntityQueryEnumerator<SubGridComponent, MapGridComponent, TransformComponent>();
        while (subs.MoveNext(out var subUid, out _, out var grid, out var subXform))
        {
            if (subXform.MapID == MapId.Nullspace)
                continue;

            var worldAabb = _transform.GetWorldMatrix(subXform).TransformBox(grid.LocalAABB).Enlarged(0.5f);
            _looseBuffer.Clear();
            _lookup.GetEntitiesIntersecting(subXform.MapID, worldAabb, _looseBuffer,
                LookupFlags.Dynamic | LookupFlags.Sundries | LookupFlags.Approximate);

            foreach (var ent in _looseBuffer)
            {
                if (_frozenNow.Contains(ent) || _gridQuery.HasComp(ent) || HasComp<MobStateComponent>(ent))
                    continue;

                var xform = Transform(ent);
                if (xform.Anchored || xform.MapUid is not { } map)
                    continue;
                if (xform.ParentUid != xform.GridUid && xform.ParentUid != map)
                    continue;

                if (!IsOverFloor(subUid, _transform.GetWorldPosition(xform), out _))
                    continue;

                _frozenNow.Add(ent);
                if (xform.GridTraversal)
                    xform.GridTraversal = false;
            }
        }

        foreach (var ent in _frozenLoose)
        {
            if (_frozenNow.Contains(ent))
                continue;

            if (TryComp(ent, out TransformComponent? xform) && !xform.GridTraversal)
                xform.GridTraversal = true;
        }

        _frozenLoose.Clear();
        _frozenLoose.UnionWith(_frozenNow);
    }

    private void Evaluate(EntityUid uid, TransformComponent xform)
    {
        if (_timing.ApplyingState)
            return;

        // Client: only touch what we predict (local player). Everyone else comes from server state.
        if (_net.IsClient && (!_physicsQuery.TryComp(uid, out var body) || !body.Predict))
            return;

        if (xform.MapUid is not { } mapUid || xform.MapID == MapId.Nullspace || xform.Anchored)
            return;

        // Only manage mobs standing on a grid or the map (not in containers / buckled to things).
        if (xform.ParentUid != xform.GridUid && xform.ParentUid != mapUid)
            return;

        var worldPos = _transform.GetWorldPosition(xform);
        var aboardAny = xform.GridUid is { } g && _subQuery.HasComp(g);

        // Cheap reject: nowhere near any SubGrid and traversal already normal.
        if (!aboardAny && xform.GridTraversal && !NearAnySubGrid(xform.MapID, worldPos))
            return;

        _grids.Clear();
        _mapManager.FindGridsIntersecting(xform.MapID,
            Box2.CenteredAround(worldPos, new Vector2(ProbeRange * 2f)), ref _grids, approx: true, includeMap: false);

        var nearSub = false;
        foreach (var grid in _grids)
        {
            if (_subQuery.HasComp(grid.Owner))
            {
                nearSub = true;
                break;
            }
        }

        var aboard = aboardAny ? xform.GridUid : null;

        if (!nearSub && aboard == null)
        {
            if (!xform.GridTraversal)
                xform.GridTraversal = true;
            return;
        }

        // We decide parenting near SubGrids; the engine's pick is not deterministic here.
        if (xform.GridTraversal)
            xform.GridTraversal = false;

        // 1. Aboard and still over our own floor.
        if (aboard is { } ownSub && IsOverFloor(ownSub, worldPos, out _))
            return;

        // 2. Boarding.
        if (aboard == null)
        {
            var weightless = _gravity.IsWeightless(uid);
            foreach (var (gridUid, _) in _grids)
            {
                if (!_subQuery.TryComp(gridUid, out var sub) || !IsOverFloor(gridUid, worldPos, out var tile))
                    continue;

                if (weightless || sub.BoardingTiles.Contains(tile))
                {
                    Reparent(uid, xform, gridUid);
                    return;
                }

                // 3. Over pad floor that isn't a boarding point: stay put.
                return;
            }
        }

        // 4. Off SubGrid floor (or never on one): real grid under us, else the map.
        EntityUid target = mapUid;
        var preferred = aboard is { } leaving && _subQuery.TryComp(leaving, out var leavingSub)
            ? leavingSub.HostGrid
            : xform.GridUid;

        if (preferred is { } pref && !_subQuery.HasComp(pref) && IsOverFloor(pref, worldPos, out _))
        {
            target = pref;
        }
        else
        {
            foreach (var (gridUid, _) in _grids)
            {
                if (_subQuery.HasComp(gridUid) || !IsOverFloor(gridUid, worldPos, out _))
                    continue;

                target = gridUid;
                break;
            }
        }

        // Moving between two SubGrids is handled by rule 2 on the next evaluation.
        if (target == xform.ParentUid)
            return;

        var fell = aboard is { } from && IsFall(uid, from, worldPos);
        Reparent(uid, xform, target);

        if (fell)
            ApplyFall(uid);
    }

    /// <summary>Leaving a pad under gravity anywhere except at / next to a boarding tile.</summary>
    private bool IsFall(EntityUid mob, EntityUid subUid, Vector2 worldPos)
    {
        if (_gravity.IsWeightless(mob))
            return false;

        if (!_subQuery.TryComp(subUid, out var sub) || !_gridQuery.TryComp(subUid, out var grid))
            return false;

        var tile = _map.WorldToTile(subUid, grid, worldPos);
        if (sub.BoardingTiles.Contains(tile))
            return false;

        foreach (var offset in Neighbours)
        {
            if (sub.BoardingTiles.Contains(tile + offset))
                return false;
        }

        return true;
    }

    private void ApplyFall(EntityUid mob)
    {
        _stun.TryKnockdown(mob, FallStun, true);

        // Damage is not predicted — apply once, authoritatively.
        if (_net.IsServer)
        {
            _damageable.TryChangeDamage(mob,
                new DamageSpecifier { DamageDict = { ["Blunt"] = FallDamage } });
        }
    }

    private readonly List<(MapId Map, Box2 Bounds)> _subBounds = new();
    private GameTick _subBoundsTick = GameTick.Zero;

    private bool NearAnySubGrid(MapId mapId, Vector2 worldPos)
    {
        if (_subBoundsTick != _timing.CurTick)
        {
            _subBoundsTick = _timing.CurTick;
            _subBounds.Clear();
            var query = EntityQueryEnumerator<SubGridComponent, MapGridComponent, TransformComponent>();
            while (query.MoveNext(out _, out _, out var grid, out var gxform))
            {
                if (gxform.MapID == MapId.Nullspace)
                    continue;

                var bounds = _transform.GetWorldMatrix(gxform).TransformBox(grid.LocalAABB).Enlarged(ProbeRange + 0.5f);
                _subBounds.Add((gxform.MapID, bounds));
            }
        }

        foreach (var (map, bounds) in _subBounds)
        {
            if (map == mapId && bounds.Contains(worldPos))
                return true;
        }

        return false;
    }

    private bool IsOverFloor(EntityUid gridUid, Vector2 worldPos, out Vector2i tile)
    {
        tile = default;
        if (!_gridQuery.TryComp(gridUid, out var grid))
            return false;

        tile = _map.WorldToTile(gridUid, grid, worldPos);
        return _map.TryGetTileRef(gridUid, grid, tile, out var tileRef) && !tileRef.Tile.IsEmpty;
    }

    private void Reparent(EntityUid uid, TransformComponent xform, EntityUid newParent)
    {
        _reparenting = uid;
        try
        {
            _transform.SetParent(uid, xform, newParent);
        }
        finally
        {
            _reparenting = default;
        }
    }
}
