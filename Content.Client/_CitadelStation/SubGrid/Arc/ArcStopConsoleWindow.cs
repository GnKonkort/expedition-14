using System.Linq;
using System.Numerics;
using Content.Client._CitadelStation.SubGrid.UI;
using Content.Client.Stylesheets;
using Content.Shared._CitadelStation.SubGrid;
using Content.Shared._CitadelStation.SubGrid.Arc;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using static Robust.Client.UserInterface.Controls.BoxContainer;

namespace Content.Client._CitadelStation.SubGrid.Arc;

/// <summary>Arc stop console: Network / Schedule / Build hover tabs.</summary>
public sealed class ArcStopConsoleWindow : DefaultWindow
{
    private enum Tool : byte { Floor, Steps, Core, Console, Eraser }

    private static readonly Color OkColor = Color.FromHex("#5ad16b");
    private static readonly Color BadColor = Color.FromHex("#ff6b5f");
    private static readonly Color DimColor = Color.FromHex("#9aa0a6");

    public event Action<NetEntity>? OnSend;
    public event Action<List<ArcScheduleEntry>, bool>? OnSchedule;
    public event Action<SubGridFabricatorCell[], int>? OnBlueprint;
    public event Action<SubGridFabricatorCell[], int>? OnBuild;

    // Network tab
    private readonly Label _homeLabel = new();
    private readonly Label _countsLabel = new();
    private readonly Label _hoversLabel = new();
    private readonly Label _statusLabel = new();
    private readonly ItemList _stopList = new() { VerticalExpand = true, MinHeight = 160 };
    private readonly Button _callHere;
    private readonly Button _sendSelected;

    // Schedule tab
    private readonly CheckBox _runSchedule;
    private readonly ItemList _scheduleList = new() { VerticalExpand = true, MinHeight = 160 };
    private readonly OptionButton _scheduleStop = new() { HorizontalExpand = true };
    private readonly LineEdit _dwell = new() { Text = "8", MinWidth = 50 };

    // Build tab
    private readonly SubGridBlueprintCanvas _canvas = new();
    private readonly SubGridFabricatorCell[] _blueprint = new SubGridFabricatorCell[SubGridFabricatorConstants.CellCount];
    private readonly Dictionary<Tool, Button> _tools = new();
    private readonly OptionButton _platforms = new();
    private readonly Label _buildStatus = new();
    private readonly Button _buildButton;

    private Tool _tool = Tool.Floor;
    private NetEntity? _home;
    private List<ArcStopInfo> _stops = new();
    private readonly List<ArcScheduleEntry> _schedule = new();
    private int _platformCount = 1;
    private bool _hoverExists;
    private bool _scheduleDirty;

    public ArcStopConsoleWindow()
    {
        Title = Loc.GetString("arc-console-title");
        MinSize = SetSize = new Vector2(640, 640);

        var tabs = new TabContainer { HorizontalExpand = true, VerticalExpand = true };

        // ── Network ────────────────────────────────────────────────────
        var network = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6, Margin = new Thickness(8) };
        network.AddChild(_homeLabel);
        network.AddChild(_countsLabel);
        network.AddChild(_hoversLabel);
        network.AddChild(_statusLabel);
        network.AddChild(_stopList);
        var netButtons = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 6 };
        _callHere = new Button { Text = Loc.GetString("arc-console-call-here"), HorizontalExpand = true, StyleClasses = { StyleBase.ButtonCaution } };
        _callHere.OnPressed += _ =>
        {
            if (_home is { } home)
                OnSend?.Invoke(home);
        };
        _sendSelected = new Button { Text = Loc.GetString("arc-console-send"), HorizontalExpand = true };
        _sendSelected.OnPressed += _ =>
        {
            if (SelectedStop() is { } stop)
                OnSend?.Invoke(stop);
        };
        netButtons.AddChild(_callHere);
        netButtons.AddChild(_sendSelected);
        network.AddChild(netButtons);
        tabs.AddChild(network);

        // ── Schedule ───────────────────────────────────────────────────
        var schedule = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6, Margin = new Thickness(8) };
        _runSchedule = new CheckBox { Text = Loc.GetString("arc-console-schedule-run") };
        _runSchedule.OnToggled += _ => _scheduleDirty = true;
        schedule.AddChild(_runSchedule);
        schedule.AddChild(_scheduleList);

        var addRow = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 6 };
        addRow.AddChild(_scheduleStop);
        addRow.AddChild(new Label { Text = Loc.GetString("arc-console-schedule-dwell") });
        addRow.AddChild(_dwell);
        var add = new Button { Text = Loc.GetString("arc-console-schedule-add") };
        add.OnPressed += _ => AddScheduleEntry();
        addRow.AddChild(add);
        schedule.AddChild(addRow);

        var editRow = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 6 };
        var up = new Button { Text = Loc.GetString("arc-console-schedule-up"), HorizontalExpand = true };
        up.OnPressed += _ => MoveScheduleUp();
        var remove = new Button { Text = Loc.GetString("arc-console-schedule-remove"), HorizontalExpand = true };
        remove.OnPressed += _ => RemoveScheduleEntry();
        var apply = new Button { Text = Loc.GetString("arc-console-schedule-apply"), HorizontalExpand = true, StyleClasses = { StyleBase.ButtonCaution } };
        apply.OnPressed += _ =>
        {
            _scheduleDirty = false;
            OnSchedule?.Invoke(_schedule.ToList(), _runSchedule.Pressed);
        };
        editRow.AddChild(up);
        editRow.AddChild(remove);
        editRow.AddChild(apply);
        schedule.AddChild(editRow);
        _scheduleStop.OnItemSelected += args => _scheduleStop.SelectId(args.Id);
        tabs.AddChild(schedule);

        // ── Build hover ────────────────────────────────────────────────
        var build = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 12, Margin = new Thickness(8) };
        _canvas.Cells = _blueprint;
        _canvas.Type = SubGridVehicleType.ArcHover;
        _canvas.CellStroked += OnCellStroked;
        _canvas.StrokeFinished += () => OnBlueprint?.Invoke((SubGridFabricatorCell[]) _blueprint.Clone(), _platformCount);
        _canvas.PreviewFor = (x, y) => _tool == Tool.Eraser ? SubGridFabricatorCell.Empty : Resolve(x, y);
        build.AddChild(_canvas);

        var side = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6, HorizontalExpand = true };
        foreach (var (tool, loc) in new[]
                 {
                     (Tool.Floor, "subgrid-fab-tool-floor"), (Tool.Steps, "subgrid-fab-tool-stairs"),
                     (Tool.Core, "subgrid-fab-tool-core"), (Tool.Console, "subgrid-fab-tool-console"),
                     (Tool.Eraser, "subgrid-fab-tool-erase"),
                 })
        {
            var button = new Button { Text = Loc.GetString(loc), ToggleMode = true, HorizontalExpand = true };
            var t = tool;
            button.OnPressed += _ => SelectTool(t);
            _tools[tool] = button;
            side.AddChild(button);
        }

        var platformsRow = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 6 };
        platformsRow.AddChild(new Label { Text = Loc.GetString("arc-console-platforms") });
        for (var i = 1; i <= 3; i++)
        {
            _platforms.AddItem(i.ToString(), i);
        }
        _platforms.OnItemSelected += args =>
        {
            _platforms.SelectId(args.Id);
            _platformCount = args.Id;
            OnBlueprint?.Invoke((SubGridFabricatorCell[]) _blueprint.Clone(), _platformCount);
        };
        platformsRow.AddChild(_platforms);
        side.AddChild(platformsRow);

        var template = new Button { Text = Loc.GetString("subgrid-fab-template"), HorizontalExpand = true };
        template.OnPressed += _ =>
        {
            Array.Copy(SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.ArcHover), _blueprint, _blueprint.Length);
            RefreshBuild();
            OnBlueprint?.Invoke((SubGridFabricatorCell[]) _blueprint.Clone(), _platformCount);
        };
        side.AddChild(template);

        side.AddChild(new Control { VerticalExpand = true });
        side.AddChild(_buildStatus);
        _buildButton = new Button { Text = Loc.GetString("arc-console-build"), HorizontalExpand = true, MinHeight = 36, StyleClasses = { StyleBase.ButtonCaution } };
        _buildButton.OnPressed += _ => OnBuild?.Invoke((SubGridFabricatorCell[]) _blueprint.Clone(), _platformCount);
        side.AddChild(_buildButton);
        build.AddChild(side);
        tabs.AddChild(build);

        TabContainer.SetTabTitle(network, Loc.GetString("arc-console-tab-network"));
        TabContainer.SetTabTitle(schedule, Loc.GetString("arc-console-tab-schedule"));
        TabContainer.SetTabTitle(build, Loc.GetString("arc-console-tab-build"));
        Contents.AddChild(tabs);

        SelectTool(Tool.Floor);
        _platforms.SelectId(1);
    }

    public void UpdateState(ArcStopConsoleState state)
    {
        _home = state.HomeStop;
        _stops = state.Stops;
        _hoverExists = state.Hovers > 0;

        var homeName = _stops.FirstOrDefault(s => s.Stop == state.HomeStop)?.Name;
        _homeLabel.Text = homeName != null
            ? Loc.GetString("arc-console-home", ("stop", homeName))
            : Loc.GetString("arc-console-home-none");
        _countsLabel.Text = Loc.GetString("arc-console-stops", ("count", _stops.Count));
        _hoversLabel.Text = Loc.GetString("arc-console-hovers", ("count", state.Hovers), ("platforms", state.HoverPlatforms));
        _statusLabel.Text = Loc.GetString("arc-console-status", ("status", state.HoverStatus));
        _statusLabel.FontColorOverride = _hoverExists ? OkColor : DimColor;

        // Keep the list selection across refreshes.
        var selected = SelectedStop();
        _stopList.Clear();
        foreach (var stop in _stops)
        {
            var item = _stopList.AddItem(stop.Stop == _home ? $"▶ {stop.Name}" : stop.Name);
            item.Metadata = stop.Stop;
            if (stop.Stop == selected)
                item.Selected = true;
        }

        _scheduleStop.Clear();
        for (var i = 0; i < _stops.Count; i++)
        {
            _scheduleStop.AddItem(_stops[i].Name, i);
        }

        // Don't overwrite a schedule being edited.
        if (!_scheduleDirty)
        {
            _schedule.Clear();
            _schedule.AddRange(state.Schedule);
            _runSchedule.Pressed = state.RunSchedule;
            RefreshSchedule();
        }

        if (!_canvas.Stroking && state.Blueprint.Length == _blueprint.Length)
            Array.Copy(state.Blueprint, _blueprint, _blueprint.Length);
        _platformCount = state.Platforms;
        _platforms.SelectId(state.Platforms);

        _callHere.Disabled = !_hoverExists || _home == null;
        _sendSelected.Disabled = !_hoverExists;
        RefreshBuild();
    }

    private NetEntity? SelectedStop()
    {
        foreach (var item in _stopList)
        {
            if (item.Selected && item.Metadata is NetEntity stop)
                return stop;
        }

        return null;
    }

    #region Schedule

    private void AddScheduleEntry()
    {
        var index = _scheduleStop.SelectedId;
        if (index < 0 || index >= _stops.Count)
            return;

        var dwell = float.TryParse(_dwell.Text, out var d) ? Math.Clamp(d, 1f, 600f) : 8f;
        _schedule.Add(new ArcScheduleEntry(_stops[index].Stop, dwell));
        _scheduleDirty = true;
        RefreshSchedule();
    }

    private int SelectedScheduleIndex()
    {
        for (var i = 0; i < _scheduleList.Count; i++)
        {
            if (_scheduleList[i].Selected)
                return i;
        }

        return -1;
    }

    private void RemoveScheduleEntry()
    {
        var i = SelectedScheduleIndex();
        if (i < 0)
            return;

        _schedule.RemoveAt(i);
        _scheduleDirty = true;
        RefreshSchedule();
    }

    private void MoveScheduleUp()
    {
        var i = SelectedScheduleIndex();
        if (i <= 0)
            return;

        (_schedule[i - 1], _schedule[i]) = (_schedule[i], _schedule[i - 1]);
        _scheduleDirty = true;
        RefreshSchedule();
        _scheduleList[i - 1].Selected = true;
    }

    private void RefreshSchedule()
    {
        _scheduleList.Clear();
        for (var i = 0; i < _schedule.Count; i++)
        {
            var entry = _schedule[i];
            var name = _stops.FirstOrDefault(s => s.Stop == entry.Stop)?.Name ?? "?";
            _scheduleList.AddItem($"{i + 1}. {name} — {entry.Dwell:0} s");
        }
    }

    #endregion

    #region Build

    private void SelectTool(Tool tool)
    {
        _tool = tool;
        foreach (var (t, b) in _tools)
        {
            b.Pressed = t == tool;
        }
    }

    private SubGridFabricatorCell Resolve(int x, int y)
    {
        switch (_tool)
        {
            case Tool.Floor:
                return SubGridFabricatorCell.Floor;
            case Tool.Core:
                return SubGridFabricatorCell.Core;
            case Tool.Console:
                return SubGridFabricatorCell.Console;
            case Tool.Steps:
            {
                var idx = SubGridFabricatorConstants.Index(x, y);
                var saved = _blueprint[idx];
                if (!SubGridFabricatorConstants.IsOccupied(saved))
                    _blueprint[idx] = SubGridFabricatorCell.Floor;
                var dir = SubGridFabricatorConstants.PickOutwardDir(_blueprint, x, y, false, SubGridFabricatorConstants.GetDir(saved));
                _blueprint[idx] = saved;
                return SubGridFabricatorConstants.Stairs(dir ?? SubGridFabricatorDir.West);
            }
            default:
                return SubGridFabricatorCell.Empty;
        }
    }

    private void OnCellStroked(int x, int y, bool erase)
    {
        var next = erase || _tool == Tool.Eraser ? SubGridFabricatorCell.Empty : Resolve(x, y);
        if (next is SubGridFabricatorCell.Core or SubGridFabricatorCell.Console)
        {
            for (var i = 0; i < _blueprint.Length; i++)
            {
                if (_blueprint[i] == next)
                    _blueprint[i] = SubGridFabricatorCell.Floor;
            }
        }

        _blueprint[SubGridFabricatorConstants.Index(x, y)] = next;
        RefreshBuild();
    }

    private void RefreshBuild()
    {
        var report = SubGridFabricatorConstants.Analyze(_blueprint, SubGridVehicleType.ArcHover);
        _canvas.BadCells = report.BadCells;

        if (_hoverExists)
        {
            _buildStatus.Text = Loc.GetString("arc-build-exists");
            _buildStatus.FontColorOverride = BadColor;
        }
        else if (!report.Valid)
        {
            _buildStatus.Text = Loc.GetString(report.FirstErrorLocId() ?? "arc-build-invalid");
            _buildStatus.FontColorOverride = BadColor;
        }
        else
        {
            _buildStatus.Text = Loc.GetString("subgrid-fab-ready");
            _buildStatus.FontColorOverride = OkColor;
        }

        _buildButton.Disabled = _hoverExists || !report.Valid || _home == null;
    }

    #endregion
}
