using Content.Server.Destructible;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Popups;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._CitadelStation.SubGrid.Systems;

/// <summary>
/// Raised on a SubGrid to ask whether something still holds it together.
/// The core check is built in; other systems (arc hover network) can veto.
/// </summary>
[ByRefEvent]
public record struct SubGridIntegrityCheckEvent(bool Supported = true);

/// <summary>
/// SubGrid tiles cannot exist without a working antigrav core. A pad without one (core destroyed / broken /
/// missing, or vetoed via <see cref="SubGridIntegrityCheckEvent"/>) cannot drive and, after a short grace
/// period, comes apart: every <see cref="DecayInterval"/> an outer tile is removed and everything anchored
/// on it is broken. The tile picked never splits the pad in two. The empty grid is deleted at the end.
/// </summary>
public sealed class SubGridDecaySystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly DestructibleSystem _destructible = default!;
    [Dependency] private readonly SubGridAntigravSystem _antigrav = default!;

    /// <summary>Time without support before the pad starts coming apart (lets you swap a core).</summary>
    public static readonly TimeSpan GracePeriod = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DecayInterval = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.5);

    private readonly Dictionary<EntityUid, TimeSpan> _unsupportedSince = new();
    private readonly Dictionary<EntityUid, TimeSpan> _nextDecay = new();
    private readonly HashSet<Vector2i> _tiles = new();
    private readonly HashSet<Vector2i> _seen = new();
    private readonly Queue<Vector2i> _queue = new();
    private readonly List<Vector2i> _candidates = new();
    private readonly List<EntityUid> _anchored = new();
    private TimeSpan _nextCheck;

    private static readonly Vector2i[] Neighbours = { new(0, 1), new(1, 0), new(0, -1), new(-1, 0) };

    public bool IsSupported(EntityUid subGrid)
    {
        if (!_antigrav.HasWorkingCore(subGrid))
            return false;

        // Explicit 'true': new() on a record struct ignores the parameter default and yields false.
        var ev = new SubGridIntegrityCheckEvent(true);
        RaiseLocalEvent(subGrid, ref ev);
        return ev.Supported;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _nextCheck)
            return;
        _nextCheck = now + CheckInterval;

        var query = EntityQueryEnumerator<SubGridComponent, MapGridComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var sub, out var grid, out var xform))
        {
            if (xform.MapID == MapId.Nullspace || TerminatingOrDeleted(uid))
                continue;

            if (IsSupported(uid))
            {
                _unsupportedSince.Remove(uid);
                _nextDecay.Remove(uid);
                continue;
            }

            // No core: no movement, ever.
            if (sub.DriveEnabled)
                _antigrav.ParkGrid(uid, sub);

            if (!_unsupportedSince.TryGetValue(uid, out var since))
            {
                _unsupportedSince[uid] = now;
                _popup.PopupCoordinates(Loc.GetString("subgrid-decay-start"), xform.Coordinates, PopupType.LargeCaution);
                continue;
            }

            if (now - since < GracePeriod)
                continue;

            if (_nextDecay.TryGetValue(uid, out var next) && now < next)
                continue;

            _nextDecay[uid] = now + DecayInterval;
            DecayOneTile(uid, grid);
        }

        // Forget deleted grids.
        if (_unsupportedSince.Count > 0)
        {
            foreach (var uid in new List<EntityUid>(_unsupportedSince.Keys))
            {
                if (TerminatingOrDeleted(uid))
                {
                    _unsupportedSince.Remove(uid);
                    _nextDecay.Remove(uid);
                }
            }
        }
    }

    /// <summary>Remove one outer tile (never one that would split the pad) and break what was anchored on it.</summary>
    public void DecayOneTile(EntityUid uid, MapGridComponent grid)
    {
        _tiles.Clear();
        var enumerator = _map.GetAllTilesEnumerator(uid, grid);
        while (enumerator.MoveNext(out var tileRef))
        {
            if (tileRef is { } t && !t.Tile.IsEmpty)
                _tiles.Add(t.GridIndices);
        }

        if (_tiles.Count <= 1)
        {
            foreach (var last in _tiles)
            {
                BreakAnchoredOn(uid, grid, last);
            }

            QueueDel(uid);
            return;
        }

        // Outer tiles first (fewest neighbours), and only ones whose removal keeps the pad in one piece.
        _candidates.Clear();
        var fewest = int.MaxValue;
        foreach (var tile in _tiles)
        {
            var n = 0;
            foreach (var off in Neighbours)
            {
                if (_tiles.Contains(tile + off))
                    n++;
            }

            if (n > fewest)
                continue;

            if (!StaysConnectedWithout(tile))
                continue;

            if (n < fewest)
            {
                fewest = n;
                _candidates.Clear();
            }

            _candidates.Add(tile);
        }

        if (_candidates.Count == 0)
            return;

        var pick = _random.Pick(_candidates);
        BreakAnchoredOn(uid, grid, pick);
        _map.SetTile(uid, grid, pick, Tile.Empty);
    }

    private bool StaysConnectedWithout(Vector2i removed)
    {
        Vector2i? start = null;
        foreach (var t in _tiles)
        {
            if (t != removed)
            {
                start = t;
                break;
            }
        }

        if (start == null)
            return true;

        _seen.Clear();
        _queue.Clear();
        _seen.Add(start.Value);
        _queue.Enqueue(start.Value);
        while (_queue.TryDequeue(out var cur))
        {
            foreach (var off in Neighbours)
            {
                var next = cur + off;
                if (next == removed || !_tiles.Contains(next) || !_seen.Add(next))
                    continue;
                _queue.Enqueue(next);
            }
        }

        return _seen.Count == _tiles.Count - 1;
    }

    /// <summary>Everything anchored on the tile breaks (destruction behaviours run: debris, parts…).</summary>
    private void BreakAnchoredOn(EntityUid uid, MapGridComponent grid, Vector2i tile)
    {
        _anchored.Clear();
        var anchored = _map.GetAnchoredEntitiesEnumerator(uid, grid, tile);
        while (anchored.MoveNext(out var ent))
        {
            _anchored.Add(ent.Value);
        }

        foreach (var ent in _anchored)
        {
            if (TerminatingOrDeleted(ent))
                continue;

            if (_destructible.TryGetDestroyedAt(ent, out var destroyedAt))
            {
                var damage = new DamageSpecifier();
                damage.DamageDict["Structural"] = destroyedAt.Value + 1;
                _damageable.TryChangeDamage(ent, damage, ignoreResistances: true);
            }

            if (!TerminatingOrDeleted(ent))
                QueueDel(ent);
        }
    }
}
