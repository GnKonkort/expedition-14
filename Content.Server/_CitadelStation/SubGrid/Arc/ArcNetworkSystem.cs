using System.Linq;
using System.Numerics;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared._CitadelStation.SubGrid.Arc;
using Robust.Shared.Physics.Dynamics.Joints;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server._CitadelStation.SubGrid.Arc;

/// <summary>
/// Arc stop network: turns multitool links (ArcPathOut → ArcPathIn) into an undirected graph of stops,
/// ropes grids together where a link spans two grids, and answers graph queries (network, shortest path).
/// </summary>
public sealed class ArcNetworkSystem : EntitySystem
{
    public const string PathOut = "ArcPathOut";
    public const string PathIn = "ArcPathIn";
    public const string CallPort = "ArcCall";
    public const string ConsoleOut = "ArcConsoleLink";
    public const string ConsoleIn = "ArcConsoleIn";

    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedJointSystem _joints = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private static readonly TimeSpan RebuildInterval = TimeSpan.FromSeconds(1);

    private bool _dirty = true;
    private TimeSpan _nextRebuild;

    /// <summary>Ropes currently in place, keyed by the (ordered) stop pair.</summary>
    private readonly Dictionary<(EntityUid, EntityUid), (EntityUid GridA, EntityUid GridB, string Id)> _ropes = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ArcStopComponent, NewLinkEvent>(OnLinkChanged);
        SubscribeLocalEvent<ArcStopComponent, PortDisconnectedEvent>(OnPortDisconnected);
        SubscribeLocalEvent<ArcStopComponent, ComponentShutdown>(OnStopShutdown);
        SubscribeLocalEvent<ArcStopComponent, MapInitEvent>(OnStopMapInit);
        SubscribeLocalEvent<ArcStopComponent, AnchorStateChangedEvent>(OnAnchorChanged);
    }

    private void OnLinkChanged(Entity<ArcStopComponent> ent, ref NewLinkEvent args) => _dirty = true;
    private void OnPortDisconnected(Entity<ArcStopComponent> ent, ref PortDisconnectedEvent args) => _dirty = true;
    private void OnStopMapInit(Entity<ArcStopComponent> ent, ref MapInitEvent args) => _dirty = true;
    private void OnAnchorChanged(Entity<ArcStopComponent> ent, ref AnchorStateChangedEvent args) => _dirty = true;

    private void OnStopShutdown(Entity<ArcStopComponent> ent, ref ComponentShutdown args)
    {
        foreach (var other in ent.Comp.Links)
        {
            if (TryComp(other, out ArcStopComponent? otherStop) && otherStop.Links.Remove(ent))
                Dirty(other, otherStop);
        }

        ent.Comp.Links.Clear();
        _dirty = true;
    }

    public void MarkDirty() => _dirty = true;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_dirty && _timing.CurTime < _nextRebuild)
            return;

        _dirty = false;
        _nextRebuild = _timing.CurTime + RebuildInterval;
        Rebuild();
    }

    /// <summary>Recompute every stop's link set from device links, then sync ropes.</summary>
    public void Rebuild()
    {
        var adjacency = new Dictionary<EntityUid, HashSet<EntityUid>>();
        var stops = EntityQueryEnumerator<ArcStopComponent, DeviceLinkSourceComponent>();
        while (stops.MoveNext(out var uid, out _, out var source))
        {
            foreach (var (sink, ports) in source.LinkedPorts)
            {
                if (!ports.Any(p => p.Source == PathOut && p.Sink == PathIn))
                    continue;
                if (!HasComp<ArcStopComponent>(sink) || TerminatingOrDeleted(sink) || sink == uid)
                    continue;

                AddEdge(adjacency, uid, sink);
                AddEdge(adjacency, sink, uid);
            }
        }

        var all = EntityQueryEnumerator<ArcStopComponent>();
        while (all.MoveNext(out var uid, out var stop))
        {
            var want = adjacency.GetValueOrDefault(uid) ?? new HashSet<EntityUid>();
            if (stop.Links.SetEquals(want))
                continue;

            stop.Links = want;
            Dirty(uid, stop);
        }

        SyncRopes(adjacency);
    }

    private static void AddEdge(Dictionary<EntityUid, HashSet<EntityUid>> adjacency, EntityUid a, EntityUid b)
    {
        if (!adjacency.TryGetValue(a, out var set))
        {
            set = new HashSet<EntityUid>();
            adjacency[a] = set;
        }

        set.Add(b);
    }

    /// <summary>
    /// A link between stops on two different grids is a rope: the grids may close in but never get further
    /// apart than when it was laid, so one grid tows the other.
    /// </summary>
    private void SyncRopes(Dictionary<EntityUid, HashSet<EntityUid>> adjacency)
    {
        var wanted = new HashSet<(EntityUid, EntityUid)>();
        foreach (var (a, links) in adjacency)
        {
            foreach (var b in links)
            {
                var key = a.Id < b.Id ? (a, b) : (b, a);
                var xa = Transform(key.Item1);
                var xb = Transform(key.Item2);
                if (xa.GridUid is not { } gridA || xb.GridUid is not { } gridB || gridA == gridB)
                    continue;

                wanted.Add(key);
                if (_ropes.TryGetValue(key, out var rope) && rope.GridA == gridA && rope.GridB == gridB)
                    continue;

                if (_ropes.TryGetValue(key, out var stale))
                    _joints.RemoveJoint(stale.GridA, stale.Id);

                var id = $"arc-rope-{key.Item1.Id}-{key.Item2.Id}";
                var joint = _joints.CreateDistanceJoint(gridA, gridB, xa.LocalPosition, xb.LocalPosition, id);
                joint.MinLength = 0f;
                joint.MaxLength = joint.Length;
                joint.Stiffness = 0f;
                joint.Damping = 0f;
                joint.CollideConnected = true;
                _ropes[key] = (gridA, gridB, id);
            }
        }

        foreach (var key in _ropes.Keys.ToList())
        {
            if (wanted.Contains(key))
                continue;

            var rope = _ropes[key];
            if (!TerminatingOrDeleted(rope.GridA))
                _joints.RemoveJoint(rope.GridA, rope.Id);
            _ropes.Remove(key);
        }
    }

    public bool HasRope(EntityUid a, EntityUid b) => _ropes.ContainsKey(a.Id < b.Id ? (a, b) : (b, a));

    public Vector2 StopWorld(EntityUid stop) => _transform.GetWorldPosition(stop);

    /// <summary>All stops reachable from <paramref name="stop"/> (including itself).</summary>
    public HashSet<EntityUid> GetNetwork(EntityUid stop)
    {
        var seen = new HashSet<EntityUid>();
        if (!HasComp<ArcStopComponent>(stop))
            return seen;

        var queue = new Queue<EntityUid>();
        seen.Add(stop);
        queue.Enqueue(stop);
        while (queue.TryDequeue(out var cur))
        {
            if (!TryComp(cur, out ArcStopComponent? comp))
                continue;

            foreach (var next in comp.Links)
            {
                if (seen.Add(next))
                    queue.Enqueue(next);
            }
        }

        return seen;
    }

    public bool AreLinked(EntityUid a, EntityUid b) =>
        TryComp(a, out ArcStopComponent? comp) && comp.Links.Contains(b);

    /// <summary>Shortest path (by path length) from <paramref name="from"/> to <paramref name="to"/>; null if unreachable.</summary>
    public List<EntityUid>? ShortestPath(EntityUid from, EntityUid to)
    {
        if (from == to)
            return new List<EntityUid> { from };

        var dist = new Dictionary<EntityUid, float> { [from] = 0f };
        var prev = new Dictionary<EntityUid, EntityUid>();
        var open = new PriorityQueue<EntityUid, float>();
        open.Enqueue(from, 0f);

        while (open.TryDequeue(out var cur, out var d))
        {
            if (cur == to)
                break;
            if (d > dist.GetValueOrDefault(cur, float.MaxValue))
                continue;
            if (!TryComp(cur, out ArcStopComponent? comp))
                continue;

            var curPos = StopWorld(cur);
            foreach (var next in comp.Links)
            {
                var nd = d + (StopWorld(next) - curPos).Length();
                if (nd >= dist.GetValueOrDefault(next, float.MaxValue))
                    continue;

                dist[next] = nd;
                prev[next] = cur;
                open.Enqueue(next, nd);
            }
        }

        if (!prev.ContainsKey(to))
            return null;

        var path = new List<EntityUid> { to };
        var node = to;
        while (prev.TryGetValue(node, out var p))
        {
            path.Add(p);
            node = p;
        }

        path.Reverse();
        return path;
    }

    /// <summary>Display name for a stop: its entity name plus a short id so identical stops are distinguishable.</summary>
    public string StopName(EntityUid stop) => $"{Name(stop)} #{GetNetEntity(stop).Id}";
}
