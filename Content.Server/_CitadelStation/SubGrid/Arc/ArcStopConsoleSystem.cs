using System.Linq;
using Content.Server.Popups;
using Content.Shared.DeviceLinking;
using Content.Shared.UserInterface;
using Content.Shared._CitadelStation.SubGrid;
using Content.Shared._CitadelStation.SubGrid.Arc;
using Robust.Server.GameObjects;
using Robust.Shared.Timing;

namespace Content.Server._CitadelStation.SubGrid.Arc;

/// <summary>
/// Stop console: network overview (stops, hovers), call here / send to a stop, the hover's looping schedule,
/// and the hover builder (steps + core + console, 1–3 coupled platforms; one hover per network).
/// </summary>
public sealed class ArcStopConsoleSystem : EntitySystem
{
    [Dependency] private readonly ArcNetworkSystem _network = default!;
    [Dependency] private readonly ArcTrainSystem _trains = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);
    private TimeSpan _nextRefresh;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ArcStopConsoleComponent, AfterActivatableUIOpenEvent>(OnOpen);
        SubscribeLocalEvent<ArcStopConsoleComponent, ArcSendHoverMessage>(OnSend);
        SubscribeLocalEvent<ArcStopConsoleComponent, ArcSetScheduleMessage>(OnSchedule);
        SubscribeLocalEvent<ArcStopConsoleComponent, ArcSetHoverBlueprintMessage>(OnSetBlueprint);
        SubscribeLocalEvent<ArcStopConsoleComponent, ArcBuildHoverMessage>(OnBuild);
    }

    /// <summary>Stop this console controls: the multitool-linked one, else the nearest stop in range.</summary>
    public EntityUid? GetHomeStop(Entity<ArcStopConsoleComponent> ent)
    {
        if (TryComp(ent, out DeviceLinkSourceComponent? source))
        {
            foreach (var (sink, ports) in source.LinkedPorts)
            {
                if (HasComp<ArcStopComponent>(sink) && ports.Any(p => p.Source == ArcNetworkSystem.ConsoleOut))
                    return sink;
            }
        }

        EntityUid? best = null;
        var bestDist = float.MaxValue;
        var pos = Transform(ent).Coordinates;
        foreach (var stop in _lookup.GetEntitiesInRange<ArcStopComponent>(pos, ent.Comp.AutoStopRange))
        {
            var d = (Transform(stop).Coordinates.Position - pos.Position).LengthSquared();
            if (Transform(stop).ParentUid != Transform(ent).ParentUid)
                d += 0.01f;
            if (d >= bestDist)
                continue;

            bestDist = d;
            best = stop;
        }

        return best;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_timing.CurTime < _nextRefresh)
            return;
        _nextRefresh = _timing.CurTime + RefreshInterval;

        // Live status for open consoles (hover position, counts).
        var query = EntityQueryEnumerator<ArcStopConsoleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_ui.IsUiOpen(uid, ArcStopConsoleUiKey.Key))
                UpdateState((uid, comp));
        }
    }

    private void OnOpen(Entity<ArcStopConsoleComponent> ent, ref AfterActivatableUIOpenEvent args) => UpdateState(ent);

    private void OnSend(Entity<ArcStopConsoleComponent> ent, ref ArcSendHoverMessage args)
    {
        var stop = GetEntity(args.Stop);
        if (!HasComp<ArcStopComponent>(stop) || !_trains.CallTo(stop))
            _popup.PopupEntity(Loc.GetString("arc-console-no-hover"), ent, args.Actor);

        UpdateState(ent);
    }

    private void OnSchedule(Entity<ArcStopConsoleComponent> ent, ref ArcSetScheduleMessage args)
    {
        if (GetHomeStop(ent) is not { } home || _trains.FindTrain(home) is not { } train)
            return;

        var network = _network.GetNetwork(home);
        var schedule = new List<(EntityUid, float)>();
        foreach (var entry in args.Schedule)
        {
            var stop = GetEntity(entry.Stop);
            if (network.Contains(stop))
                schedule.Add((stop, Math.Clamp(entry.Dwell, 1f, 600f)));
        }

        _trains.SetSchedule(train, schedule, args.Run);
        UpdateState(ent);
    }

    private void OnSetBlueprint(Entity<ArcStopConsoleComponent> ent, ref ArcSetHoverBlueprintMessage args)
    {
        if (args.Cells.Length != SubGridFabricatorConstants.CellCount)
            return;

        Array.Copy(args.Cells, ent.Comp.Blueprint, SubGridFabricatorConstants.CellCount);
        ent.Comp.Platforms = Math.Clamp(args.Platforms, 1, ArcTrainSystem.MaxPlatforms);
        UpdateState(ent);
    }

    private void OnBuild(Entity<ArcStopConsoleComponent> ent, ref ArcBuildHoverMessage args)
    {
        if (args.Cells.Length != SubGridFabricatorConstants.CellCount)
            return;

        Array.Copy(args.Cells, ent.Comp.Blueprint, SubGridFabricatorConstants.CellCount);
        ent.Comp.Platforms = Math.Clamp(args.Platforms, 1, ArcTrainSystem.MaxPlatforms);

        if (GetHomeStop(ent) is not { } home)
        {
            _popup.PopupEntity(Loc.GetString("arc-console-no-stop"), ent, args.Actor);
            return;
        }

        if (!_trains.TryBuild(home, ent.Comp.Blueprint, ent.Comp.Platforms, out var error))
            _popup.PopupEntity(Loc.GetString(error ?? "arc-build-invalid"), ent, args.Actor);
        else
            _popup.PopupEntity(Loc.GetString("arc-build-done"), ent, args.Actor);

        UpdateState(ent);
    }

    public void UpdateState(Entity<ArcStopConsoleComponent> ent)
    {
        var home = GetHomeStop(ent);
        var stops = new List<ArcStopInfo>();
        var schedule = new List<ArcScheduleEntry>();
        var hovers = 0;
        var platforms = 0;
        var status = Loc.GetString("arc-status-none");
        var run = false;

        if (home is { } h)
        {
            foreach (var stop in _network.GetNetwork(h).OrderBy(s => s.Id))
            {
                stops.Add(new ArcStopInfo(GetNetEntity(stop), _network.StopName(stop)));
            }

            if (_trains.FindTrain(h) is { } train)
            {
                hovers = 1;
                platforms = train.Comp.Platforms.Count;
                status = _trains.Status(train.Comp);
                run = train.Comp.RunSchedule;
                foreach (var (stop, dwell) in train.Comp.Schedule)
                {
                    schedule.Add(new ArcScheduleEntry(GetNetEntity(stop), dwell));
                }
            }
        }

        var state = new ArcStopConsoleState(
            home == null ? null : GetNetEntity(home.Value),
            stops,
            hovers,
            platforms,
            status,
            schedule,
            run,
            (SubGridFabricatorCell[]) ent.Comp.Blueprint.Clone(),
            ent.Comp.Platforms);

        _ui.SetUiState(ent.Owner, ArcStopConsoleUiKey.Key, state);
    }
}
