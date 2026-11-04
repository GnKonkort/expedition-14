using System.Numerics;
using Content.Client.Stylesheets;
using Content.Shared._CitadelStation.SubGrid;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using static Robust.Client.UserInterface.Controls.BoxContainer;

namespace Content.Client._CitadelStation.SubGrid.UI;

/// <summary>
/// Sub-grid fabricator designer.
/// Left: the blueprint canvas (north up; the fabricator sits above the top edge).
/// Right: tools, facing, a live requirement checklist, materials and actions.
/// </summary>
public sealed class SubGridFabricatorWindow : DefaultWindow
{
    private enum Tool : byte
    {
        Floor,
        Stairs,
        Thruster,
        Core,
        Console,
        Gyroscope,
        Wheel,
        Eraser,
    }

    private static readonly Color OkColor = Color.FromHex("#5ad16b");
    private static readonly Color BadColor = Color.FromHex("#ff6b5f");
    private static readonly Color DimColor = Color.FromHex("#9aa0a6");

    private const int UndoLimit = 50;

    private readonly SubGridBlueprintCanvas _canvas;
    private readonly SubGridFabricatorCell[] _blueprint = new SubGridFabricatorCell[SubGridFabricatorConstants.CellCount];
    private readonly LinkedList<SubGridFabricatorCell[]> _undo = new();

    private readonly Dictionary<Tool, Button> _toolButtons = new();
    private readonly Dictionary<SubGridVehicleType, Button> _typeButtons = new();
    private readonly Label _typeHint;
    private readonly Label _wheelsLabel;
    private readonly Dictionary<int, Button> _facingButtons = new(); // -1 = auto, 0..3 = SubGridFabricatorDir
    private readonly BoxContainer _facingRow;
    private readonly Label _toolHint;

    private readonly Label _tilesLabel;
    private readonly Label _connectedLabel;
    private readonly Label _coreLabel;
    private readonly Label _consoleLabel;
    private readonly Label _gyroLabel;
    private readonly Label _stairsLabel;
    private readonly Label _thrusterDirsLabel;
    private readonly Label _thrusterEdgeLabel;
    private readonly Label _steelLabel;
    private readonly Label _uraniumLabel;
    private readonly Label _statusLabel;
    private readonly Button _assembleButton;
    private readonly Button _undoButton;

    private Tool _tool = Tool.Floor;
    private SubGridVehicleType _type = SubGridVehicleType.Car;
    private SubGridFabricatorDir? _facing; // null = auto
    private bool _strokeSnapshotTaken;
    private bool _strokeFirstCell;
    private bool _materialsOk;

    /// <summary>Full blueprint after an edit; the BUI forwards it to the server.</summary>
    public event Action<SubGridFabricatorCell[], SubGridVehicleType>? OnBlueprintChanged;
    public event Action<SubGridFabricatorCell[], SubGridVehicleType>? OnAssemble;
    public event Action? OnClear;

    public SubGridFabricatorWindow()
    {
        Title = Loc.GetString("subgrid-fab-title");
        MinSize = SetSize = new Vector2(720, 640);

        var root = new BoxContainer
        {
            Orientation = LayoutOrientation.Horizontal,
            Margin = new Thickness(8),
            SeparationOverride = 12,
            HorizontalExpand = true,
            VerticalExpand = true,
        };

        // ── Left: canvas ────────────────────────────────────────────────
        var left = new BoxContainer
        {
            Orientation = LayoutOrientation.Vertical,
            SeparationOverride = 4,
        };

        left.AddChild(new Label
        {
            Text = Loc.GetString("subgrid-fab-front"),
            HorizontalAlignment = HAlignment.Center,
            FontColorOverride = Color.FromHex("#d6a72a"),
        });

        _canvas = new SubGridBlueprintCanvas
        {
            HorizontalAlignment = HAlignment.Center,
        };
        _canvas.Cells = _blueprint;
        _canvas.CellStroked += OnCellStroked;
        _canvas.StrokeFinished += OnStrokeFinished;
        _canvas.PreviewFor = PreviewAt;

        var canvasFrame = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = Color.FromHex("#14161a"),
                BorderColor = Color.FromHex("#3a3f45"),
                BorderThickness = new Thickness(1),
                ContentMarginLeftOverride = 6,
                ContentMarginRightOverride = 6,
                ContentMarginTopOverride = 6,
                ContentMarginBottomOverride = 6,
            },
        };
        canvasFrame.AddChild(_canvas);
        left.AddChild(canvasFrame);

        left.AddChild(new Label
        {
            Text = Loc.GetString("subgrid-fab-controls"),
            FontColorOverride = DimColor,
            HorizontalAlignment = HAlignment.Center,
        });

        root.AddChild(left);

        // ── Right: tools / checklist / actions ─────────────────────────
        var right = new BoxContainer
        {
            Orientation = LayoutOrientation.Vertical,
            SeparationOverride = 6,
            HorizontalExpand = true,
            VerticalExpand = true,
        };

        right.AddChild(Heading("subgrid-fab-section-type"));
        var types = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 4, HorizontalExpand = true };
        AddType(types, SubGridVehicleType.Car, "subgrid-fab-type-car");
        AddType(types, SubGridVehicleType.Tank, "subgrid-fab-type-tank");
        AddType(types, SubGridVehicleType.Fighter, "subgrid-fab-type-fighter");
        AddType(types, SubGridVehicleType.Hover, "subgrid-fab-type-hover");
        right.AddChild(types);
        _typeHint = new Label { FontColorOverride = DimColor, HorizontalExpand = true };
        right.AddChild(_typeHint);

        right.AddChild(Heading("subgrid-fab-section-tools"));

        var tools = new GridContainer { Columns = 2, HSeparationOverride = 4, VSeparationOverride = 4, HorizontalExpand = true };
        AddTool(tools, Tool.Floor, "subgrid-fab-tool-floor", SubGridBlueprintCanvas.FloorColor);
        AddTool(tools, Tool.Stairs, "subgrid-fab-tool-stairs", SubGridBlueprintCanvas.StairsColor);
        AddTool(tools, Tool.Wheel, "subgrid-fab-tool-wheel", SubGridBlueprintCanvas.WheelColor);
        AddTool(tools, Tool.Thruster, "subgrid-fab-tool-thruster", SubGridBlueprintCanvas.ThrusterColor);
        AddTool(tools, Tool.Gyroscope, "subgrid-fab-tool-gyro", SubGridBlueprintCanvas.GyroColor);
        AddTool(tools, Tool.Core, "subgrid-fab-tool-core", SubGridBlueprintCanvas.CoreColor);
        AddTool(tools, Tool.Console, "subgrid-fab-tool-console", SubGridBlueprintCanvas.ConsoleColor);
        AddTool(tools, Tool.Eraser, "subgrid-fab-tool-erase", SubGridBlueprintCanvas.EmptyColor);
        right.AddChild(tools);

        _toolHint = new Label { FontColorOverride = DimColor, HorizontalExpand = true };
        right.AddChild(_toolHint);

        _facingRow = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 4 };
        _facingRow.AddChild(new Label { Text = Loc.GetString("subgrid-fab-facing"), MinWidth = 60 });
        AddFacing(-1, "subgrid-fab-facing-auto");
        AddFacing((int) SubGridFabricatorDir.North, "subgrid-fab-facing-n");
        AddFacing((int) SubGridFabricatorDir.East, "subgrid-fab-facing-e");
        AddFacing((int) SubGridFabricatorDir.South, "subgrid-fab-facing-s");
        AddFacing((int) SubGridFabricatorDir.West, "subgrid-fab-facing-w");
        right.AddChild(_facingRow);

        right.AddChild(Heading("subgrid-fab-section-requirements"));
        _tilesLabel = CheckLabel(right);
        _connectedLabel = CheckLabel(right);
        _coreLabel = CheckLabel(right);
        _consoleLabel = CheckLabel(right);
        _gyroLabel = CheckLabel(right);
        _wheelsLabel = CheckLabel(right);
        _stairsLabel = CheckLabel(right);
        _thrusterDirsLabel = CheckLabel(right);
        _thrusterEdgeLabel = CheckLabel(right);

        right.AddChild(Heading("subgrid-fab-section-materials"));
        _steelLabel = CheckLabel(right);
        _uraniumLabel = CheckLabel(right);
        right.AddChild(new Label
        {
            Text = Loc.GetString("subgrid-fab-materials-hint"),
            FontColorOverride = DimColor,
        });

        right.AddChild(new Control { VerticalExpand = true });

        var actions = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 4, HorizontalExpand = true };
        _undoButton = new Button { Text = Loc.GetString("subgrid-fab-undo"), HorizontalExpand = true };
        _undoButton.OnPressed += _ => Undo();
        actions.AddChild(_undoButton);

        var clear = new Button { Text = Loc.GetString("subgrid-fab-clear"), HorizontalExpand = true };
        clear.OnPressed += _ =>
        {
            PushUndo();
            Array.Clear(_blueprint);
            Changed(sendFull: false);
            OnClear?.Invoke();
        };
        actions.AddChild(clear);

        var template = new Button
        {
            Text = Loc.GetString("subgrid-fab-template"),
            HorizontalExpand = true,
            ToolTip = Loc.GetString("subgrid-fab-template-tooltip"),
        };
        template.OnPressed += _ =>
        {
            PushUndo();
            Array.Copy(SubGridFabricatorConstants.StarterTemplate(_type), _blueprint, SubGridFabricatorConstants.CellCount);
            Changed();
        };
        actions.AddChild(template);
        right.AddChild(actions);

        _statusLabel = new Label { HorizontalExpand = true };
        right.AddChild(_statusLabel);

        _assembleButton = new Button
        {
            Text = Loc.GetString("subgrid-fab-assemble"),
            HorizontalExpand = true,
            MinHeight = 36,
            StyleClasses = { StyleBase.ButtonCaution },
        };
        _assembleButton.OnPressed += _ =>
        {
            if (!SubGridFabricatorConstants.Analyze(_blueprint, _type).Valid)
                return;

            OnAssemble?.Invoke((SubGridFabricatorCell[]) _blueprint.Clone(), _type);
        };
        right.AddChild(_assembleButton);

        root.AddChild(right);
        Contents.AddChild(root);

        SelectType(_type, notify: false);
        SelectTool(Tool.Floor);
        SelectFacing(-1);
        Refresh();
    }

    #region Building blocks

    private static Label Heading(string locId) => new()
    {
        Text = Loc.GetString(locId),
        StyleClasses = { StyleBase.StyleClassLabelHeading },
    };

    private static Label CheckLabel(BoxContainer parent)
    {
        var label = new Label();
        parent.AddChild(label);
        return label;
    }

    private void AddTool(GridContainer grid, Tool tool, string locId, Color swatch)
    {
        var button = new Button { ToggleMode = true, HorizontalExpand = true, MinHeight = 28 };
        var content = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 6 };
        content.AddChild(new PanelContainer
        {
            MinSize = new Vector2(14, 14),
            VerticalAlignment = VAlignment.Center,
            PanelOverride = new StyleBoxFlat { BackgroundColor = swatch, BorderColor = Color.Black, BorderThickness = new Thickness(1) },
        });
        content.AddChild(new Label { Text = Loc.GetString(locId) });
        button.AddChild(content);
        button.OnPressed += _ => SelectTool(tool);
        _toolButtons[tool] = button;
        grid.AddChild(button);
    }

    private void AddType(BoxContainer row, SubGridVehicleType type, string locId)
    {
        var button = new Button { Text = Loc.GetString(locId), ToggleMode = true, HorizontalExpand = true };
        button.OnPressed += _ => SelectType(type, notify: true);
        _typeButtons[type] = button;
        row.AddChild(button);
    }

    private void SelectType(SubGridVehicleType type, bool notify)
    {
        var changed = _type != type;
        _type = type;
        foreach (var (t, b) in _typeButtons)
        {
            b.Pressed = t == type;
        }

        _typeHint.Text = Loc.GetString(type switch
        {
            SubGridVehicleType.Car => "subgrid-fab-type-car-hint",
            SubGridVehicleType.Tank => "subgrid-fab-type-tank-hint",
            SubGridVehicleType.Fighter => "subgrid-fab-type-fighter-hint",
            _ => "subgrid-fab-type-hover-hint",
        });

        // Wheels only exist on cars.
        var wheels = type == SubGridVehicleType.Car;
        _toolButtons[Tool.Wheel].Visible = wheels;
        if (!wheels && _tool == Tool.Wheel)
            SelectTool(Tool.Floor);
        else
            SelectTool(_tool);

        _canvas.Type = type;
        Refresh();

        if (notify && changed)
            OnBlueprintChanged?.Invoke((SubGridFabricatorCell[]) _blueprint.Clone(), _type);
    }

    private void AddFacing(int key, string locId)
    {
        var button = new Button { Text = Loc.GetString(locId), ToggleMode = true, MinWidth = 34 };
        button.OnPressed += _ => SelectFacing(key);
        _facingButtons[key] = button;
        _facingRow.AddChild(button);
    }

    private void SelectTool(Tool tool)
    {
        _tool = tool;
        foreach (var (t, b) in _toolButtons)
        {
            b.Pressed = t == tool;
        }

        _toolHint.Text = Loc.GetString(tool switch
        {
            Tool.Floor => "subgrid-fab-hint-floor",
            Tool.Stairs => "subgrid-fab-hint-stairs",
            Tool.Thruster => _type is SubGridVehicleType.Car or SubGridVehicleType.Tank
                ? "subgrid-fab-hint-thruster-ground"
                : "subgrid-fab-hint-thruster",
            Tool.Wheel => "subgrid-fab-hint-wheel",
            Tool.Core => "subgrid-fab-hint-core",
            Tool.Console => "subgrid-fab-hint-console",
            Tool.Gyroscope => "subgrid-fab-hint-gyro",
            _ => "subgrid-fab-hint-erase",
        });

        _facingRow.Visible = tool is Tool.Stairs or Tool.Thruster or Tool.Wheel;
    }

    private void SelectFacing(int key)
    {
        _facing = key < 0 ? null : (SubGridFabricatorDir) key;
        foreach (var (k, b) in _facingButtons)
        {
            b.Pressed = k == key;
        }
    }

    #endregion

    #region Editing

    private void OnCellStroked(int x, int y, bool erase)
    {
        if (!_strokeSnapshotTaken)
        {
            PushUndo();
            _strokeSnapshotTaken = true;
            _strokeFirstCell = true;
        }

        var idx = SubGridFabricatorConstants.Index(x, y);
        var current = _blueprint[idx];
        var next = erase || _tool == Tool.Eraser ? SubGridFabricatorCell.Empty : Resolve(x, y, current, _strokeFirstCell);
        _strokeFirstCell = false;

        if (next == current)
            return;

        // Only one core and one console: moving it, not adding a second.
        if (next is SubGridFabricatorCell.Core or SubGridFabricatorCell.Console)
        {
            for (var i = 0; i < _blueprint.Length; i++)
            {
                if (_blueprint[i] == next)
                    _blueprint[i] = SubGridFabricatorCell.Floor;
            }
        }

        _blueprint[idx] = next;
        Refresh();
    }

    private void OnStrokeFinished()
    {
        if (!_strokeSnapshotTaken)
            return;

        _strokeSnapshotTaken = false;
        // Drop the snapshot if the stroke changed nothing.
        if (_undo.Last is { } last && last.Value.AsSpan().SequenceEqual(_blueprint))
            _undo.RemoveLast();

        Changed();
    }

    /// <summary>What the current tool places at (x, y).</summary>
    private SubGridFabricatorCell Resolve(int x, int y, SubGridFabricatorCell current, bool freshClick)
    {
        switch (_tool)
        {
            case Tool.Floor:
                return SubGridFabricatorCell.Floor;
            case Tool.Core:
                return SubGridFabricatorCell.Core;
            case Tool.Console:
                return SubGridFabricatorCell.Console;
            case Tool.Gyroscope:
                return SubGridFabricatorCell.Gyroscope;
            case Tool.Wheel:
            {
                if (freshClick && SubGridFabricatorConstants.IsWheel(current) && _facing == null)
                    return SubGridFabricatorConstants.Wheel(NextDir(x, y, false, SubGridFabricatorConstants.GetDir(current)!.Value));

                return SubGridFabricatorConstants.Wheel(WheelDirFor(x, y));
            }
            case Tool.Stairs:
            case Tool.Thruster:
            {
                var thruster = _tool == Tool.Thruster;
                var sameKind = thruster ? SubGridFabricatorConstants.IsThruster(current) : SubGridFabricatorConstants.IsStairs(current);

                // Clicking an existing piece of the same kind rotates it.
                if (freshClick && sameKind && _facing == null)
                    return Make(thruster, NextDir(x, y, thruster, SubGridFabricatorConstants.GetDir(current)!.Value));

                return Make(thruster, DirFor(x, y, thruster));
            }
            default:
                return SubGridFabricatorCell.Empty;
        }
    }

    private SubGridFabricatorDir DirFor(int x, int y, bool thruster)
    {
        if (_facing is { } manual)
            return manual;

        // Evaluate as if this cell is already part of the hull.
        var idx = SubGridFabricatorConstants.Index(x, y);
        var saved = _blueprint[idx];
        if (!SubGridFabricatorConstants.IsOccupied(saved))
            _blueprint[idx] = SubGridFabricatorCell.Floor;

        var preferred = SubGridFabricatorConstants.GetDir(saved);
        var dir = SubGridFabricatorConstants.PickOutwardDir(_blueprint, x, y, thruster, preferred);
        _blueprint[idx] = saved;

        return dir ?? preferred ?? SubGridFabricatorDir.North;
    }

    private SubGridFabricatorDir WheelDirFor(int x, int y)
    {
        if (_facing is { } manual)
            return manual;

        var idx = SubGridFabricatorConstants.Index(x, y);
        var saved = _blueprint[idx];
        if (!SubGridFabricatorConstants.IsOccupied(saved))
            _blueprint[idx] = SubGridFabricatorCell.Floor;

        var preferred = SubGridFabricatorConstants.GetDir(saved);
        var dir = SubGridFabricatorConstants.PickWheelDir(_blueprint, x, y, preferred);
        _blueprint[idx] = saved;

        return dir ?? preferred ?? SubGridFabricatorDir.West;
    }

    private SubGridFabricatorDir NextDir(int x, int y, bool thruster, SubGridFabricatorDir from)
    {
        // Cycle through the directions that actually face outward here; all four if none do.
        for (var step = 1; step <= 4; step++)
        {
            var dir = (SubGridFabricatorDir) (((int) from + step) % 4);
            if (SubGridFabricatorConstants.IsOutwardEdge(_blueprint, x, y, dir))
                return dir;
        }

        return (SubGridFabricatorDir) (((int) from + 1) % 4);
    }

    private static SubGridFabricatorCell Make(bool thruster, SubGridFabricatorDir dir) =>
        thruster ? SubGridFabricatorConstants.Thruster(dir) : SubGridFabricatorConstants.Stairs(dir);

    private SubGridFabricatorCell PreviewAt(int x, int y)
    {
        if (_tool == Tool.Eraser)
            return SubGridFabricatorCell.Empty;

        var current = _blueprint[SubGridFabricatorConstants.Index(x, y)];
        return Resolve(x, y, current, freshClick: true);
    }

    private void PushUndo()
    {
        _undo.AddLast((SubGridFabricatorCell[]) _blueprint.Clone());
        while (_undo.Count > UndoLimit)
        {
            _undo.RemoveFirst();
        }
    }

    private void Undo()
    {
        if (_undo.Last is not { } last)
            return;

        _undo.RemoveLast();
        Array.Copy(last.Value, _blueprint, SubGridFabricatorConstants.CellCount);
        Changed();
    }

    private void Changed(bool sendFull = true)
    {
        Refresh();
        if (sendFull)
            OnBlueprintChanged?.Invoke((SubGridFabricatorCell[]) _blueprint.Clone(), _type);
    }

    #endregion

    public void UpdateState(SubGridFabricatorBoundUserInterfaceState state)
    {
        // Don't yank the canvas out from under an active stroke; the server echo will match afterwards.
        if (!_canvas.Stroking && state.Cells.Length == SubGridFabricatorConstants.CellCount)
        {
            Array.Copy(state.Cells, _blueprint, SubGridFabricatorConstants.CellCount);
            if (state.Type != _type)
                SelectType(state.Type, notify: false);
        }

        var steelOk = state.SteelAvailable >= state.SteelRequired;
        var uraniumOk = state.UraniumAvailable >= state.UraniumRequired;
        SetCheck(_steelLabel, steelOk, Loc.GetString("subgrid-fab-req-steel",
            ("have", state.SteelAvailable), ("need", state.SteelRequired)));
        SetCheck(_uraniumLabel, uraniumOk, Loc.GetString("subgrid-fab-req-uranium",
            ("have", state.UraniumAvailable), ("need", state.UraniumRequired)));
        _materialsOk = steelOk && uraniumOk;

        Refresh();
    }

    private void Refresh()
    {
        var report = SubGridFabricatorConstants.Analyze(_blueprint, _type);
        _canvas.BadCells = report.BadCells;

        _tilesLabel.Text = Loc.GetString("subgrid-fab-req-tiles", ("count", report.Tiles), ("max", SubGridFabricatorConstants.CellCount));
        _tilesLabel.FontColorOverride = report.HasTiles ? DimColor : BadColor;

        SetCheck(_connectedLabel, report.HasTiles && report.Connected, Loc.GetString("subgrid-fab-req-connected"));
        SetCheck(_coreLabel, report.CoreOk, Loc.GetString("subgrid-fab-req-core", ("count", report.Cores)));
        SetCheck(_consoleLabel, report.ConsoleOk, Loc.GetString("subgrid-fab-req-console", ("count", report.Consoles)));
        if (report.GyroRequired)
            SetCheck(_gyroLabel, report.GyroOk, Loc.GetString("subgrid-fab-req-gyro", ("count", report.Gyros)));
        else
            SetOptional(_gyroLabel, Loc.GetString("subgrid-fab-req-gyro-optional", ("count", report.Gyros)));

        _wheelsLabel.Visible = report.WheelsAllowed || report.WheelTotal > 0 || report.BadWheels > 0;
        SetCheck(_wheelsLabel, report.WheelsOk, report.WheelsAllowed
            ? Loc.GetString("subgrid-fab-req-wheels",
                ("count", report.WheelTotal), ("min", SubGridFabricatorConstants.MinWheels), ("bad", report.BadWheels))
            : Loc.GetString("subgrid-fab-req-wheels-not-allowed"));
        SetCheck(_stairsLabel, report.StairsOk, Loc.GetString("subgrid-fab-req-stairs",
            ("count", report.Stairs), ("bad", report.BadStairs)));
        var thrusterText = Loc.GetString(report.ThrusterDirsRequired ? "subgrid-fab-req-thrusters" : "subgrid-fab-req-thrusters-optional",
            ("n", report.Thrusters[(int) SubGridFabricatorDir.North]),
            ("e", report.Thrusters[(int) SubGridFabricatorDir.East]),
            ("s", report.Thrusters[(int) SubGridFabricatorDir.South]),
            ("w", report.Thrusters[(int) SubGridFabricatorDir.West]));
        if (report.ThrusterDirsRequired)
            SetCheck(_thrusterDirsLabel, report.ThrusterDirsOk, thrusterText);
        else
            SetOptional(_thrusterDirsLabel, thrusterText);
        SetCheck(_thrusterEdgeLabel, report.ThrusterEdgesOk, Loc.GetString("subgrid-fab-req-thruster-edge",
            ("bad", report.BadThrusters)));

        if (!report.Valid)
        {
            _statusLabel.Text = Loc.GetString(report.FirstErrorLocId() ?? "subgrid-fab-err-empty");
            _statusLabel.FontColorOverride = BadColor;
        }
        else if (!_materialsOk)
        {
            _statusLabel.Text = Loc.GetString("subgrid-fab-need-materials");
            _statusLabel.FontColorOverride = BadColor;
        }
        else
        {
            _statusLabel.Text = Loc.GetString("subgrid-fab-ready");
            _statusLabel.FontColorOverride = OkColor;
        }

        _assembleButton.Disabled = !report.Valid || !_materialsOk;
        _undoButton.Disabled = _undo.Count == 0;
    }

    private static void SetOptional(Label label, string text)
    {
        label.Text = "• " + text;
        label.FontColorOverride = DimColor;
    }

    private static void SetCheck(Label label, bool ok, string text)
    {
        label.Text = (ok ? "✔ " : "✘ ") + text;
        label.FontColorOverride = ok ? OkColor : BadColor;
    }
}
