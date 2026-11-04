using System.Linq;
using System.Numerics;
using Content.Server._CitadelStation.SubGrid.Systems;
using Content.Shared.DeviceLinking.Events;
using Content.Shared._CitadelStation.SubGrid;
using Content.Shared._CitadelStation.SubGrid.Arc;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server._CitadelStation.SubGrid.Arc;

/// <summary>
/// Moves arc hover trains along the stop network.
/// <list type="bullet">
/// <item>Platforms are kinematic and placed on the path every tick (path points move with their grids).</item>
/// <item>Autopilot: called / scheduled target, shortest path, forward or reverse whichever is shorter,
/// brakes to stop exactly at the stop, then dwells.</item>
/// <item>Manual: a pilot console on any platform drives it forward / back; at a fork the straightest branch is
/// taken, reversing retraces the trail.</item>
/// <item>No network (segment unlinked / stop gone): the train stops and the platforms decay like a pad with no core.</item>
/// </list>
/// </summary>
public sealed class ArcTrainSystem : EntitySystem
{
    [Dependency] private readonly ArcNetworkSystem _network = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SubGridPadSystem _pads = default!;
    [Dependency] private readonly SubGridDecaySystem _decay = default!;
    [Dependency] private readonly SubGridMovementSystem _movement = default!;

    public const float MaxSpeed = 8f;
    public const float Accel = 2.5f;
    public const float BrakeDecel = 6f;
    public const float CoastDecel = 1.5f;
    public const float DefaultDwell = 8f;
    public const int MaxPlatforms = 3;
    private const int MaxTrail = 8;
    private const float PlatformGap = 0.6f;
    /// <summary>Minimum clearance each side between coupled platforms on a bend.</summary>
    private const float CouplingGap = 0.1f;
    private static readonly TimeSpan ManualHold = TimeSpan.FromSeconds(3);

    private readonly List<Vector2> _polyline = new();
    private readonly Dictionary<EntityUid, Vector2> _lastOrigin = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ArcHoverComponent, SubGridIntegrityCheckEvent>(OnIntegrityCheck);
        SubscribeLocalEvent<ArcStopComponent, SignalReceivedEvent>(OnStopSignal);
    }

    #region Queries

    /// <summary>The train riding the network <paramref name="stop"/> belongs to, if any.</summary>
    public Entity<ArcTrainComponent>? FindTrain(EntityUid stop)
    {
        var network = _network.GetNetwork(stop);
        if (network.Count == 0)
            return null;

        var query = EntityQueryEnumerator<ArcTrainComponent>();
        while (query.MoveNext(out var uid, out var train))
        {
            if (network.Contains(train.Back) || network.Contains(train.Front))
                return (uid, train);
        }

        return null;
    }

    /// <summary>Train is on a valid, linked segment.</summary>
    public bool OnNetwork(ArcTrainComponent train) =>
        Exists(train.Back) && Exists(train.Front) && _network.AreLinked(train.Back, train.Front);

    public string Status(ArcTrainComponent train)
    {
        if (!OnNetwork(train))
            return Loc.GetString("arc-status-derailed");
        if (train.Dwelling && train.Position >= SegmentLength(train) - 0.05f)
            return Loc.GetString("arc-status-at", ("stop", _network.StopName(train.Front)));
        if (train.Dwelling && train.Position <= 0.05f)
            return Loc.GetString("arc-status-at", ("stop", _network.StopName(train.Back)));
        if (train.Target is { } target)
            return Loc.GetString("arc-status-heading", ("stop", _network.StopName(target)));
        return MathF.Abs(train.Speed) > 0.05f ? Loc.GetString("arc-status-manual") : Loc.GetString("arc-status-idle");
    }

    #endregion

    #region Commands

    /// <summary>Send the network's train to <paramref name="stop"/>.</summary>
    public bool CallTo(EntityUid stop)
    {
        if (FindTrain(stop) is not { } train)
            return false;

        train.Comp.Target = stop;
        train.Comp.Route.Clear();
        train.Comp.Dwelling = false;
        train.Comp.ManualUntil = TimeSpan.Zero;
        return true;
    }

    public void SetSchedule(Entity<ArcTrainComponent> train, List<(EntityUid Stop, float Dwell)> schedule, bool run)
    {
        train.Comp.Schedule = schedule;
        train.Comp.RunSchedule = run && schedule.Count > 0;
        train.Comp.ScheduleIndex = 0;
        if (train.Comp.RunSchedule && train.Comp.Target == null)
            NextScheduled(train.Comp);
    }

    /// <summary>
    /// Build a train of <paramref name="platforms"/> copies of <paramref name="cells"/> at <paramref name="stop"/>.
    /// One train per network; the stop needs at least one link to lay it on.
    /// </summary>
    public bool TryBuild(EntityUid stop, SubGridFabricatorCell[] cells, int platforms, out string? errorLoc)
    {
        errorLoc = null;
        platforms = Math.Clamp(platforms, 1, MaxPlatforms);

        if (!TryComp(stop, out ArcStopComponent? stopComp) || stopComp.Links.Count == 0)
        {
            errorLoc = "arc-build-no-path";
            return false;
        }

        if (FindTrain(stop) != null)
        {
            errorLoc = "arc-build-exists";
            return false;
        }

        if (!SubGridFabricatorConstants.Analyze(cells, SubGridVehicleType.ArcHover).Valid)
        {
            errorLoc = "arc-build-invalid";
            return false;
        }

        // Lay the train on the first link, leader at this stop facing away from that link.
        var other = stopComp.Links.First();
        var xform = Transform(stop);
        var protos = new SubGridPadComponent();
        var stopPos = _transform.GetWorldPosition(xform);
        var dir = stopPos - _network.StopWorld(other);
        var facing = dir.LengthSquared() > 0.0001f ? FacingAngle(dir) : Angle.Zero;

        var spawned = new List<EntityUid>();
        for (var i = 0; i < platforms; i++)
        {
            if (!_pads.TrySpawnVehicle(protos, xform.MapID, stopPos, facing, cells, SubGridVehicleType.ArcHover,
                    out var grid, checkBlocked: false))
            {
                foreach (var g in spawned)
                {
                    QueueDel(g);
                }

                errorLoc = "arc-build-invalid";
                return false;
            }

            spawned.Add(grid);
        }

        var leader = spawned[0];
        var train = EnsureComp<ArcTrainComponent>(leader);
        train.Platforms = spawned;
        train.Back = other;
        train.Front = stop;
        train.Position = SegmentLength(train);
        train.Speed = 0f;
        train.Dwelling = true;
        train.DwellUntil = _timing.CurTime;
        var length = Comp<MapGridComponent>(leader).LocalAABB.Height;
        train.Spacing = length + PlatformGap;

        for (var i = 0; i < spawned.Count; i++)
        {
            var hover = EnsureComp<ArcHoverComponent>(spawned[i]);
            hover.Leader = leader;
            hover.Index = i;
            Dirty(spawned[i], hover);

            PrepareArcPlatform(spawned[i]);
        }

        PlaceTrain(train, 0f);
        return true;
    }

    /// <summary>
    /// Arc platforms: kinematic (we place them), and an enabled shuttle so MoverController hands their pilot
    /// console input to us. Never drive-enabled: they don't use thrust.
    /// </summary>
    public void PrepareArcPlatform(EntityUid platform)
    {
        if (TryComp(platform, out Content.Server.Shuttles.Components.ShuttleComponent? shuttle))
            shuttle.Enabled = true;

        if (TryComp(platform, out SubGridComponent? sub) && sub.DriveEnabled)
        {
            sub.DriveEnabled = false;
            Dirty(platform, sub);
        }

        if (TryComp(platform, out PhysicsComponent? body))
        {
            _physics.SetBodyType(platform, BodyType.Kinematic, body: body);
            _physics.SetFixedRotation(platform, true, body: body);
        }
    }

    /// <summary>Pilot console input on any platform (forward = towards the train's front).</summary>
    public bool TryCaptureInput(EntityUid platform, Vector2 linearInput, float brakeInput)
    {
        if (!TryComp(platform, out ArcHoverComponent? hover) || !TryComp(hover.Leader, out ArcTrainComponent? train))
            return false;

        train.Throttle = Math.Clamp(linearInput.Y, -1f, 1f);
        train.Brake = Math.Clamp(brakeInput, 0f, 1f);
        train.InputTick = _timing.CurTick;
        if (MathF.Abs(train.Throttle) > 0.01f || train.Brake > 0.01f)
        {
            train.ManualUntil = _timing.CurTime + ManualHold;
            train.Target = null;
            train.Route.Clear();
            train.Dwelling = false;
        }

        return true;
    }

    #endregion

    private void OnIntegrityCheck(Entity<ArcHoverComponent> ent, ref SubGridIntegrityCheckEvent args)
    {
        // A platform without a train or off the network has nothing holding it up.
        if (!TryComp(ent.Comp.Leader, out ArcTrainComponent? train) || !OnNetwork(train))
            args.Supported = false;
    }

    private void OnStopSignal(Entity<ArcStopComponent> ent, ref SignalReceivedEvent args)
    {
        if (args.Port == ArcNetworkSystem.CallPort)
            CallTo(ent);
    }

    /// <summary>
    /// Called by <see cref="ArcTrainController"/> after each physics solve: the platform pose we set is then
    /// final for the tick (physics already ran), so the kinematic body is never moved twice.
    /// </summary>
    public void Tick(float frameTime)
    {
        var query = EntityQueryEnumerator<ArcTrainComponent>();
        while (query.MoveNext(out var uid, out var train))
        {
            train.Platforms.RemoveAll(p => TerminatingOrDeleted(p));
            if (train.Platforms.Count == 0)
                continue;

            if (!OnNetwork(train))
            {
                // Derailed: stays where it is and comes apart (integrity veto).
                train.Speed = 0f;
                SetVelocities(train, Vector2.Zero);
                continue;
            }

            // Every platform needs its core: one dead platform stops the whole train.
            var supported = true;
            foreach (var p in train.Platforms)
            {
                if (!_decay.IsSupported(p))
                    supported = false;
            }

            Step(train, frameTime, supported);
            PlaceTrain(train, frameTime);
        }
    }

    #region Motion

    private void Step(ArcTrainComponent train, float dt, bool canMove)
    {
        var now = _timing.CurTime;
        var manual = now < train.ManualUntil;
        var fresh = _timing.CurTick.Value - train.InputTick.Value <= 1;
        var throttle = fresh ? train.Throttle : 0f;
        var brake = fresh ? train.Brake : 0f;

        if (!canMove)
        {
            train.Speed = MoveToward(train.Speed, 0f, BrakeDecel * dt);
        }
        else if (manual)
        {
            if (brake > 0.01f)
                train.Speed = MoveToward(train.Speed, 0f, BrakeDecel * dt);
            else if (MathF.Abs(throttle) > 0.01f)
            {
                // Throttle against the motion brakes hard first.
                var rate = train.Speed * throttle < 0f ? BrakeDecel : Accel;
                train.Speed = MoveToward(train.Speed, throttle * MaxSpeed, rate * dt);
            }
            else
                train.Speed = MoveToward(train.Speed, 0f, CoastDecel * dt);
        }
        else if (train.Dwelling)
        {
            train.Speed = 0f;
            if (now >= train.DwellUntil)
            {
                train.Dwelling = false;
                if (train.Target == null && train.RunSchedule)
                    NextScheduled(train);
            }
        }
        else if (train.Target is { } target)
        {
            Autopilot(train, target, dt);
        }
        else
        {
            train.Speed = MoveToward(train.Speed, 0f, CoastDecel * dt);
            if (train.RunSchedule && MathF.Abs(train.Speed) < 0.01f)
                NextScheduled(train);
        }

        if (MathF.Abs(train.Speed) < 0.0001f)
            return;

        var snapshot = Snapshot(train);
        Advance(train, train.Speed * dt);
        if (!PosesClear(train))
        {
            Restore(train, snapshot);
            train.Speed = 0f;
        }
    }

    private readonly record struct TrainSnapshot(
        EntityUid Back, EntityUid Front, float Position, List<EntityUid> Trail, List<EntityUid> Route);

    private static TrainSnapshot Snapshot(ArcTrainComponent train) =>
        new(train.Back, train.Front, train.Position, new List<EntityUid>(train.Trail), new List<EntityUid>(train.Route));

    private static void Restore(ArcTrainComponent train, TrainSnapshot s)
    {
        train.Back = s.Back;
        train.Front = s.Front;
        train.Position = s.Position;
        train.Trail = s.Trail;
        train.Route = s.Route;
    }

    private readonly HashSet<EntityUid> _ownPlatforms = new();

    /// <summary>The train's poses for its current state hit no wall / blocker / other vehicle.</summary>
    private bool PosesClear(ArcTrainComponent train)
    {
        var poses = ComputePoses(train);
        _ownPlatforms.Clear();
        _ownPlatforms.UnionWith(train.Platforms);
        for (var i = 0; i < poses.Count; i++)
        {
            var platform = train.Platforms[i];
            if (!TryComp(platform, out MapGridComponent? grid))
                continue;

            var mapId = Transform(platform).MapID;
            if (_movement.WouldHitBlockers(platform, grid, mapId, poses[i].Origin, poses[i].Angle, _ownPlatforms))
                return false;
        }

        return true;
    }

    private void Autopilot(ArcTrainComponent train, EntityUid target, float dt)
    {
        var len = SegmentLength(train);

        if (train.Route.Count == 0 && train.Front != target ||
            train.Route.Count > 0 && !train.Route.Contains(target))
        {
            // Plan ahead only (no U-turn on the segment we are on). If the target is behind us, stop and
            // turn the train around (last platform leads) instead of driving it backwards.
            var viaFront = train.Front == target ? new List<EntityUid> { target } : _network.ShortestPath(train.Front, target);
            var viaBack = train.Back == target ? new List<EntityUid> { target } : _network.ShortestPath(train.Back, target);
            var costFront = viaFront == null || viaFront.Count > 1 && viaFront[1] == train.Back
                ? float.MaxValue
                : len - train.Position + PathLength(viaFront);
            var costBack = viaBack == null || viaBack.Count > 1 && viaBack[1] == train.Front
                ? float.MaxValue
                : train.Position + PathLength(viaBack);

            if (costFront == float.MaxValue && costBack == float.MaxValue)
            {
                // Unreachable without a U-turn on a dead end: allow the flip at least.
                if (viaBack == null)
                {
                    train.Target = null;
                    return;
                }

                costBack = 0f;
            }

            if (costBack < costFront)
            {
                if (MathF.Abs(train.Speed) > 0.05f)
                {
                    train.Speed = MoveToward(train.Speed, 0f, BrakeDecel * dt);
                    return;
                }

                Flip(train);
                train.Route.Clear();
                return;
            }

            train.Route = viaFront!.Skip(1).ToList();
        }

        var remaining = len - train.Position + PathLength(Prepend(train.Front, train.Route));
        if (train.Front == target && len - train.Position < 0.05f)
        {
            Arrive(train, target);
            return;
        }

        // Moving backwards (after manual control): brake first.
        if (train.Speed < 0f)
        {
            train.Speed = MoveToward(train.Speed, 0f, BrakeDecel * dt);
            return;
        }

        var limit = MathF.Sqrt(2f * BrakeDecel * MathF.Max(remaining, 0f));
        var speed = MathF.Min(MathF.Min(train.Speed + Accel * dt, MaxSpeed), limit);
        if (remaining < 0.05f)
            speed = 0f;

        train.Speed = speed;
    }

    /// <summary>
    /// Turn the train around without moving it: the last platform becomes the leader, facing back the way
    /// the train came. The new head is where that platform already is on the path.
    /// </summary>
    public void Flip(ArcTrainComponent train)
    {
        // Path behind the current head: Front - Back - trail...; walk back to the last platform.
        var nodes = new List<EntityUid> { train.Front, train.Back };
        nodes.AddRange(train.Trail.Where(Exists));

        var remaining = (train.Platforms.Count - 1) * train.Spacing;
        var i = 1;
        var offset = train.Position; // distance from nodes[i] towards nodes[i - 1]
        while (remaining > offset && i + 1 < nodes.Count)
        {
            remaining -= offset;
            i++;
            offset = (_network.StopWorld(nodes[i - 1]) - _network.StopWorld(nodes[i])).Length();
        }

        var segLen = (_network.StopWorld(nodes[i - 1]) - _network.StopWorld(nodes[i])).Length();
        var fromNodeI = MathF.Max(offset - remaining, 0f);

        // New heading: towards nodes[i] (away from the old leader).
        var newBack = nodes[i - 1];
        var newFront = nodes[i];
        var newTrail = new List<EntityUid>();
        for (var k = i - 2; k >= 0; k--)
        {
            newTrail.Add(nodes[k]);
        }

        train.Back = newBack;
        train.Front = newFront;
        train.Position = MathF.Max(segLen - fromNodeI, 0f);
        train.Trail = newTrail;
        train.Speed = 0f;
        train.Platforms.Reverse();
    }

    private void Arrive(ArcTrainComponent train, EntityUid stop)
    {
        // Snap exactly onto the stop.
        train.Position = train.Front == stop ? SegmentLength(train) : 0f;
        train.Speed = 0f;
        train.Target = null;
        train.Route.Clear();
        train.Dwelling = true;

        var dwell = DefaultDwell;
        if (train.RunSchedule && train.Schedule.Count > 0)
        {
            var entry = train.Schedule[train.ScheduleIndex % train.Schedule.Count];
            if (entry.Stop == stop)
            {
                dwell = entry.Dwell;
                train.ScheduleIndex = (train.ScheduleIndex + 1) % train.Schedule.Count;
            }
        }

        train.DwellUntil = _timing.CurTime + TimeSpan.FromSeconds(dwell);
    }

    private void NextScheduled(ArcTrainComponent train)
    {
        if (train.Schedule.Count == 0)
            return;

        for (var i = 0; i < train.Schedule.Count; i++)
        {
            var entry = train.Schedule[train.ScheduleIndex % train.Schedule.Count];
            if (Exists(entry.Stop))
            {
                train.Target = entry.Stop;
                train.Route.Clear();
                return;
            }

            train.ScheduleIndex = (train.ScheduleIndex + 1) % train.Schedule.Count;
        }
    }

    /// <summary>Move <paramref name="delta"/> tiles along the path, crossing stops as needed.</summary>
    private void Advance(ArcTrainComponent train, float delta)
    {
        train.Position += delta;

        for (var guard = 0; guard < 8; guard++)
        {
            var len = SegmentLength(train);
            if (train.Position > len)
            {
                // Past Front: the old Back joins the trail, pick the next segment ahead.
                var next = PickAhead(train);
                if (next == null)
                {
                    train.Position = len;
                    train.Speed = MathF.Min(train.Speed, 0f);
                    return;
                }

                var over = train.Position - len;
                train.Trail.Insert(0, train.Back);
                if (train.Trail.Count > MaxTrail)
                    train.Trail.RemoveAt(train.Trail.Count - 1);
                train.Back = train.Front;
                train.Front = next.Value;
                train.Position = over;
                if (train.Route.Count > 0 && train.Route[0] == next.Value)
                    train.Route.RemoveAt(0);
                continue;
            }

            if (train.Position < 0f)
            {
                // Behind Back: retrace the trail if possible, otherwise the straightest way back.
                var prev = PickBehind(train);
                if (prev == null)
                {
                    train.Position = 0f;
                    train.Speed = MathF.Max(train.Speed, 0f);
                    return;
                }

                if (train.Trail.Count > 0 && train.Trail[0] == prev.Value)
                    train.Trail.RemoveAt(0);

                train.Front = train.Back;
                train.Back = prev.Value;
                train.Position += SegmentLength(train);
                continue;
            }

            return;
        }
    }

    private EntityUid? PickAhead(ArcTrainComponent train)
    {
        if (!TryComp(train.Front, out ArcStopComponent? front))
            return null;

        // Autopilot follows its route.
        if (train.Route.Count > 0 && front.Links.Contains(train.Route[0]))
            return train.Route[0];

        if (train.Target == train.Front)
            return null;

        return Straightest(train.Front, train.Back, front.Links);
    }

    private EntityUid? PickBehind(ArcTrainComponent train)
    {
        if (!TryComp(train.Back, out ArcStopComponent? back))
            return null;

        if (train.Trail.Count > 0 && back.Links.Contains(train.Trail[0]))
            return train.Trail[0];

        return Straightest(train.Back, train.Front, back.Links);
    }

    /// <summary>Link from <paramref name="node"/> continuing straightest away from <paramref name="cameFrom"/>.</summary>
    private EntityUid? Straightest(EntityUid node, EntityUid cameFrom, HashSet<EntityUid> links)
    {
        var nodePos = _network.StopWorld(node);
        var inDir = nodePos - _network.StopWorld(cameFrom);
        if (inDir.LengthSquared() < 0.0001f)
            inDir = Vector2.UnitY;
        inDir = Vector2.Normalize(inDir);

        EntityUid? best = null;
        var bestDot = float.MinValue;
        foreach (var link in links)
        {
            if (link == cameFrom)
                continue;

            var outDir = _network.StopWorld(link) - nodePos;
            if (outDir.LengthSquared() < 0.0001f)
                continue;

            var dot = Vector2.Dot(inDir, Vector2.Normalize(outDir));
            if (dot <= bestDot)
                continue;

            bestDot = dot;
            best = link;
        }

        return best;
    }

    #endregion

    #region Placement

    public readonly record struct PlatformPose(Vector2 Origin, Angle Angle, Vector2 Centre, Vector2 Forward);

    private readonly List<PlatformPose> _poses = new();

    /// <summary>Put every platform on the path; leader at the train position, the rest behind along the trail.</summary>
    private void PlaceTrain(ArcTrainComponent train, float dt)
    {
        var poses = ComputePoses(train);
        for (var i = 0; i < poses.Count; i++)
        {
            PlacePlatform(train.Platforms[i], poses[i], dt);
        }
    }

    /// <summary>
    /// Poses for every platform. Followers sit behind along the travelled path at least
    /// <see cref="ArcTrainComponent.Spacing"/> apart, and are pushed further back along the path until their
    /// footprint overlaps no platform ahead of them — coupled platforms never ride into each other on a bend.
    /// </summary>
    public List<PlatformPose> ComputePoses(ArcTrainComponent train)
    {
        _poses.Clear();
        if (train.Platforms.Count == 0 || !Exists(train.Back) || !Exists(train.Front))
            return _poses;

        var back = _network.StopWorld(train.Back);
        var front = _network.StopWorld(train.Front);
        var seg = front - back;
        var len = seg.Length();
        var dir = len > 0.0001f ? seg / len : Vector2.UnitY;
        var head = back + dir * Math.Clamp(train.Position, 0f, len);

        // Polyline behind the leader: head -> Back -> trail...
        _polyline.Clear();
        _polyline.Add(head);
        _polyline.Add(back);
        foreach (var stop in train.Trail)
        {
            if (Exists(stop))
                _polyline.Add(_network.StopWorld(stop));
        }

        var arc = 0f;
        for (var i = 0; i < train.Platforms.Count; i++)
        {
            if (!TryComp(train.Platforms[i], out MapGridComponent? grid))
                break;

            var bounds = grid.LocalAABB;
            if (i == 0)
            {
                _poses.Add(MakePose(bounds, head, dir));
                continue;
            }

            arc += train.Spacing;
            var (pos, forward) = SampleBehind(arc, dir);
            var pose = MakePose(bounds, pos, forward);
            for (var guard = 0; guard < 200 && OverlapsAhead(pose, bounds, train); guard++)
            {
                arc += 0.1f;
                (pos, forward) = SampleBehind(arc, dir);
                pose = MakePose(bounds, pos, forward);
            }

            _poses.Add(pose);
        }

        return _poses;
    }

    private static PlatformPose MakePose(Box2 bounds, Vector2 centre, Vector2 forward)
    {
        var angle = FacingAngle(forward);
        return new PlatformPose(centre - angle.RotateVec(bounds.Center), angle, centre, forward);
    }

    /// <summary>Footprint of <paramref name="pose"/> overlaps any pose already placed (platforms ahead).</summary>
    private bool OverlapsAhead(PlatformPose pose, Box2 bounds, ArcTrainComponent train)
    {
        for (var j = 0; j < _poses.Count; j++)
        {
            var otherBounds = TryComp(train.Platforms[j], out MapGridComponent? g) ? g.LocalAABB : bounds;
            // Inflated slightly: keep a visible gap between coupled platforms, never touch.
            if (ObbOverlap(pose.Centre, pose.Angle, bounds.Size / 2f + new Vector2(CouplingGap),
                    _poses[j].Centre, _poses[j].Angle, otherBounds.Size / 2f + new Vector2(CouplingGap)))
                return true;
        }

        return false;
    }

    /// <summary>Separating-axis test for two oriented rectangles.</summary>
    public static bool ObbOverlap(Vector2 cA, Angle rA, Vector2 hA, Vector2 cB, Angle rB, Vector2 hB)
    {
        Span<Vector2> axes = stackalloc Vector2[4];
        axes[0] = rA.RotateVec(Vector2.UnitX);
        axes[1] = rA.RotateVec(Vector2.UnitY);
        axes[2] = rB.RotateVec(Vector2.UnitX);
        axes[3] = rB.RotateVec(Vector2.UnitY);
        var d = cB - cA;
        foreach (var axis in axes)
        {
            var ra = hA.X * MathF.Abs(Vector2.Dot(axes[0], axis)) + hA.Y * MathF.Abs(Vector2.Dot(axes[1], axis));
            var rb = hB.X * MathF.Abs(Vector2.Dot(axes[2], axis)) + hB.Y * MathF.Abs(Vector2.Dot(axes[3], axis));
            if (MathF.Abs(Vector2.Dot(d, axis)) >= ra + rb)
                return false;
        }

        return true;
    }

    /// <summary>Point <paramref name="distance"/> behind the head along the polyline, with the forward direction there.</summary>
    private (Vector2 Pos, Vector2 Forward) SampleBehind(float distance, Vector2 headDir)
    {
        var remaining = distance;
        var forward = headDir;
        for (var i = 0; i + 1 < _polyline.Count; i++)
        {
            var a = _polyline[i];
            var b = _polyline[i + 1];
            var seg = b - a;
            var len = seg.Length();
            if (len < 0.0001f)
                continue;

            forward = -seg / len;
            if (remaining <= len)
                return (a + seg / len * remaining, forward);

            remaining -= len;
        }

        // Ran out of path: extend straight back.
        var last = _polyline[^1];
        return (last - forward * remaining, forward);
    }

    private void PlacePlatform(EntityUid platform, PlatformPose pose, float dt)
    {
        if (!TryComp(platform, out PhysicsComponent? body))
            return;

        var xform = Transform(platform);
        var angle = pose.Angle;
        var origin = pose.Origin;

        _transform.SetWorldPositionRotation(platform, origin, angle, xform);

        // Velocity for physics contacts: from our previous target (the transform may have been nudged by the
        // solver). The pose we just set is authoritative for this tick either way.
        var vel = Vector2.Zero;
        if (dt > 0f && _lastOrigin.TryGetValue(platform, out var last))
        {
            vel = (origin - last) / dt;
            if (vel.Length() > MaxSpeed * 2f)
                vel = Vector2.Zero; // teleport (first placement / flip)
        }

        _lastOrigin[platform] = origin;
        _physics.SetLinearVelocity(platform, vel, body: body);
        _physics.SetAngularVelocity(platform, 0f, body: body);
    }

    private void SetVelocities(ArcTrainComponent train, Vector2 vel)
    {
        foreach (var p in train.Platforms)
        {
            if (TryComp(p, out PhysicsComponent? body))
                _physics.SetLinearVelocity(p, vel, body: body);
        }
    }

    /// <summary>Rotation that points a platform's local +Y (canvas north) along <paramref name="forward"/>.</summary>
    public static Angle FacingAngle(Vector2 forward) => new(MathF.Atan2(-forward.X, forward.Y));

    #endregion

    #region Helpers

    public float SegmentLength(ArcTrainComponent train) =>
        Exists(train.Back) && Exists(train.Front)
            ? (_network.StopWorld(train.Front) - _network.StopWorld(train.Back)).Length()
            : 0f;

    private float PathLength(List<EntityUid> path)
    {
        var total = 0f;
        for (var i = 0; i + 1 < path.Count; i++)
        {
            total += (_network.StopWorld(path[i + 1]) - _network.StopWorld(path[i])).Length();
        }

        return total;
    }

    private static List<EntityUid> Prepend(EntityUid first, List<EntityUid> rest)
    {
        var list = new List<EntityUid>(rest.Count + 1) { first };
        list.AddRange(rest);
        return list;
    }

    private static float MoveToward(float current, float target, float maxDelta)
    {
        if (MathF.Abs(target - current) <= maxDelta)
            return target;
        return current + MathF.Sign(target - current) * maxDelta;
    }

    #endregion
}
