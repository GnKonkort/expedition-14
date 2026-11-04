using System.Numerics;
using Content.Shared._CitadelStation.SubGrid;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Input;

namespace Content.Client._CitadelStation.SubGrid.UI;

/// <summary>
/// Blueprint canvas: draws the 7×15 design (north up) and turns mouse strokes into cell edits.
/// Left button paints with the current tool (drag to paint many), right button erases.
/// </summary>
public sealed class SubGridBlueprintCanvas : Control
{
    public const float CellPx = 30f;
    private const float Gap = 2f;

    public static readonly Color EmptyColor = Color.FromHex("#202326");
    public static readonly Color FloorColor = Color.FromHex("#6b7076");
    public static readonly Color StairsColor = Color.FromHex("#3d78b8");
    public static readonly Color ThrusterColor = Color.FromHex("#c0483f");
    public static readonly Color CoreColor = Color.FromHex("#d6a72a");
    public static readonly Color ConsoleColor = Color.FromHex("#2f9a55");
    public static readonly Color GyroColor = Color.FromHex("#8a55d4");
    public static readonly Color WheelColor = Color.FromHex("#2a2a2e");
    private static readonly Color WheelHubColor = Color.FromHex("#9aa0a8");
    private static readonly Color TrackColor = Color.FromHex("#3a3b40");
    private static readonly Color TrackPlateColor = Color.FromHex("#6e7178");
    private static readonly Color BadColor = Color.FromHex("#ff3b3b");
    private static readonly Color HoverColor = Color.White.WithAlpha(0.85f);

    /// <summary>Raised for every cell touched by a stroke. Bool = erase (right button).</summary>
    public event Action<int, int, bool>? CellStroked;

    /// <summary>Raised once when a stroke (mouse down → up) ends.</summary>
    public event Action? StrokeFinished;

    public SubGridFabricatorCell[] Cells = new SubGridFabricatorCell[SubGridFabricatorConstants.CellCount];
    public HashSet<int> BadCells = new();

    /// <summary>Vehicle type being designed: tanks preview their automatic side tracks.</summary>
    public SubGridVehicleType Type = SubGridVehicleType.Car;

    /// <summary>Ghost of what a left click would place on the hovered cell.</summary>
    public Func<int, int, SubGridFabricatorCell>? PreviewFor;

    private (int X, int Y)? _hover;
    private bool _stroking;
    private bool _erasing;
    private (int X, int Y)? _lastStroked;

    public bool Stroking => _stroking;

    public SubGridBlueprintCanvas()
    {
        MouseFilter = MouseFilterMode.Stop;
        var size = new Vector2(
            SubGridFabricatorConstants.Width * (CellPx + Gap) - Gap,
            SubGridFabricatorConstants.Height * (CellPx + Gap) - Gap);
        MinSize = SetSize = size;
    }

    private (int X, int Y)? CellAt(Vector2 relative)
    {
        var x = (int) MathF.Floor(relative.X / (CellPx + Gap));
        var row = (int) MathF.Floor(relative.Y / (CellPx + Gap));
        var y = SubGridFabricatorConstants.Height - 1 - row;
        return SubGridFabricatorConstants.InBounds(x, y) ? (x, y) : null;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function != EngineKeyFunctions.UIClick && args.Function != EngineKeyFunctions.UIRightClick)
            return;

        _stroking = true;
        _erasing = args.Function == EngineKeyFunctions.UIRightClick;
        _lastStroked = null;
        StrokeAt(args.RelativePosition);
        args.Handle();
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);

        if (!_stroking)
            return;
        if (args.Function != EngineKeyFunctions.UIClick && args.Function != EngineKeyFunctions.UIRightClick)
            return;

        EndStroke();
        args.Handle();
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        _hover = CellAt(args.RelativePosition);

        if (_stroking)
            StrokeAt(args.RelativePosition);
    }

    protected override void MouseExited()
    {
        base.MouseExited();
        _hover = null;
        // Releasing outside the control never reaches KeyBindUp — finish the stroke here.
        if (_stroking)
            EndStroke();
    }

    private void EndStroke()
    {
        _stroking = false;
        _lastStroked = null;
        StrokeFinished?.Invoke();
    }

    private void StrokeAt(Vector2 relative)
    {
        if (CellAt(relative) is not { } cell || _lastStroked == cell)
            return;

        _lastStroked = cell;
        CellStroked?.Invoke(cell.X, cell.Y, _erasing);
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        for (var x = 0; x < SubGridFabricatorConstants.Width; x++)
        {
            for (var y = 0; y < SubGridFabricatorConstants.Height; y++)
            {
                var idx = SubGridFabricatorConstants.Index(x, y);
                var rect = CellRect(x, y);
                DrawCell(handle, rect, Cells[idx], 1f);

                if (BadCells.Contains(idx))
                    DrawOutline(handle, rect, BadColor, 2f);
            }
        }

        DrawHullAttachments(handle);

        if (_hover is { } hover && !_stroking && PreviewFor != null)
        {
            var rect = CellRect(hover.X, hover.Y);
            var ghost = PreviewFor(hover.X, hover.Y);
            if (ghost != SubGridFabricatorCell.Empty)
                DrawCell(handle, rect, ghost, 0.45f);
            DrawOutline(handle, rect, HoverColor, 1.5f);
        }
    }

    /// <summary>
    /// Wheels hang half a tile off their side; tanks get a track strip on every west / east hull edge.
    /// Drawn after all cells so they overlap the empty neighbour, like in game.
    /// </summary>
    private void DrawHullAttachments(DrawingHandleScreen handle)
    {
        for (var x = 0; x < SubGridFabricatorConstants.Width; x++)
        {
            for (var y = 0; y < SubGridFabricatorConstants.Height; y++)
            {
                var cell = Cells[SubGridFabricatorConstants.Index(x, y)];
                if (!SubGridFabricatorConstants.IsOccupied(cell))
                    continue;

                var rect = CellRect(x, y);

                if (SubGridFabricatorConstants.IsWheel(cell))
                    DrawWheel(handle, rect, SubGridFabricatorConstants.GetDir(cell)!.Value, 1f);

                if (Type != SubGridVehicleType.Tank)
                    continue;

                if (!Occupied(x - 1, y))
                    DrawTrack(handle, rect, SubGridFabricatorDir.West);
                if (!Occupied(x + 1, y))
                    DrawTrack(handle, rect, SubGridFabricatorDir.East);
            }
        }
    }

    private bool Occupied(int x, int y) =>
        SubGridFabricatorConstants.InBounds(x, y) &&
        SubGridFabricatorConstants.IsOccupied(Cells[SubGridFabricatorConstants.Index(x, y)]);

    /// <summary>Box centred on the cell edge in <paramref name="dir"/>, <paramref name="depth"/> deep, <paramref name="length"/> long.</summary>
    private static UIBox2 EdgeBox(UIBox2 rect, SubGridFabricatorDir dir, float depth, float length)
    {
        var c = rect.Center;
        var s = rect.Width;
        var half = s / 2f;
        return dir switch
        {
            SubGridFabricatorDir.North => UIBox2.FromDimensions(c.X - length / 2f, rect.Top - depth / 2f, length, depth),
            SubGridFabricatorDir.South => UIBox2.FromDimensions(c.X - length / 2f, rect.Bottom - depth / 2f, length, depth),
            SubGridFabricatorDir.West => UIBox2.FromDimensions(rect.Left - depth / 2f, c.Y - length / 2f, depth, length),
            _ => UIBox2.FromDimensions(rect.Right - depth / 2f, c.Y - length / 2f, depth, length),
        };
    }

    private static void DrawWheel(DrawingHandleScreen handle, UIBox2 rect, SubGridFabricatorDir dir, float alpha)
    {
        var s = rect.Width;
        var tire = EdgeBox(rect, dir, s * 0.42f, s * 0.7f);
        handle.DrawRect(tire, WheelColor.WithAlpha(alpha));
        var hubBox = EdgeBox(rect, dir, s * 0.16f, s * 0.26f);
        handle.DrawRect(hubBox, WheelHubColor.WithAlpha(alpha));
    }

    private static void DrawTrack(DrawingHandleScreen handle, UIBox2 rect, SubGridFabricatorDir dir)
    {
        var s = rect.Width;
        var belt = EdgeBox(rect, dir, s * 0.3f, s + 2f * UIScaleSafe(rect));
        handle.DrawRect(belt, TrackColor);
        // Plates across the belt.
        for (var i = 0; i < 4; i++)
        {
            var t = (i + 0.5f) / 4f;
            var plate = dir is SubGridFabricatorDir.West or SubGridFabricatorDir.East
                ? UIBox2.FromDimensions(belt.Left + 1f, belt.Top + t * belt.Height - 1.5f, belt.Width - 2f, 3f)
                : UIBox2.FromDimensions(belt.Left + t * belt.Width - 1.5f, belt.Top + 1f, 3f, belt.Height - 2f);
            handle.DrawRect(plate, TrackPlateColor);
        }
    }

    /// <summary>Gap between cells in pixels for this rect's scale (cells are CellPx * scale wide).</summary>
    private static float UIScaleSafe(UIBox2 rect) => rect.Width / CellPx;

    private UIBox2 CellRect(int x, int y)
    {
        var row = SubGridFabricatorConstants.Height - 1 - y;
        var left = x * (CellPx + Gap) * UIScale;
        var top = row * (CellPx + Gap) * UIScale;
        return new UIBox2(left, top, left + CellPx * UIScale, top + CellPx * UIScale);
    }

    private static void DrawOutline(DrawingHandleScreen handle, UIBox2 rect, Color color, float width)
    {
        handle.DrawRect(new UIBox2(rect.Left, rect.Top, rect.Right, rect.Top + width), color);
        handle.DrawRect(new UIBox2(rect.Left, rect.Bottom - width, rect.Right, rect.Bottom), color);
        handle.DrawRect(new UIBox2(rect.Left, rect.Top, rect.Left + width, rect.Bottom), color);
        handle.DrawRect(new UIBox2(rect.Right - width, rect.Top, rect.Right, rect.Bottom), color);
    }

    /// <summary>Simple vector icons so the canvas reads at a glance without textures.</summary>
    public static void DrawCell(DrawingHandleScreen handle, UIBox2 rect, SubGridFabricatorCell cell, float alpha)
    {
        if (cell == SubGridFabricatorCell.Empty)
        {
            handle.DrawRect(rect, EmptyColor.WithAlpha(alpha));
            return;
        }

        // Every non-empty cell is a deck tile; pieces sit on top of the floor colour.
        handle.DrawRect(rect, FloorColor.WithAlpha(alpha));

        var c = rect.Center;
        var s = rect.Width;

        if (SubGridFabricatorConstants.IsStairs(cell))
        {
            handle.DrawRect(Shrink(rect, s * 0.08f), StairsColor.WithAlpha(alpha));
            var dir = SubGridFabricatorConstants.GetDir(cell)!.Value;
            // Steps across the walking direction.
            for (var i = 0; i < 3; i++)
            {
                var t = -0.25f + i * 0.25f;
                var (ox, oy) = ScreenOffset(dir);
                var along = new Vector2(ox, oy) * (t * s);
                var across = new Vector2(oy, ox) * (s * 0.28f);
                var a = c + along - across;
                var b = c + along + across;
                handle.DrawLine(a, b, Color.White.WithAlpha(0.8f * alpha));
            }
            DrawArrow(handle, c, dir, s * 0.42f, Color.White.WithAlpha(alpha));
            return;
        }

        if (SubGridFabricatorConstants.IsWheel(cell))
        {
            // Floor tile with an axle stub; the tire itself hangs off the edge (attachment pass).
            if (alpha < 1f)
                DrawWheel(handle, rect, SubGridFabricatorConstants.GetDir(cell)!.Value, alpha);
            return;
        }

        if (SubGridFabricatorConstants.IsThruster(cell))
        {
            handle.DrawRect(Shrink(rect, s * 0.12f), ThrusterColor.WithAlpha(alpha));
            DrawArrow(handle, c, SubGridFabricatorConstants.GetDir(cell)!.Value, s * 0.42f, Color.FromHex("#ffd27a").WithAlpha(alpha));
            return;
        }

        switch (cell)
        {
            case SubGridFabricatorCell.Core:
                handle.DrawCircle(c, s * 0.36f, CoreColor.WithAlpha(alpha));
                handle.DrawCircle(c, s * 0.16f, Color.FromHex("#fff3c4").WithAlpha(alpha));
                break;
            case SubGridFabricatorCell.Console:
                handle.DrawRect(Shrink(rect, s * 0.14f), ConsoleColor.WithAlpha(alpha));
                handle.DrawRect(new UIBox2(rect.Left + s * 0.24f, rect.Top + s * 0.24f, rect.Right - s * 0.24f, rect.Top + s * 0.5f),
                    Color.FromHex("#a8f0c0").WithAlpha(alpha));
                break;
            case SubGridFabricatorCell.Gyroscope:
                handle.DrawCircle(c, s * 0.36f, GyroColor.WithAlpha(alpha));
                handle.DrawCircle(c, s * 0.22f, FloorColor.WithAlpha(alpha));
                handle.DrawCircle(c, s * 0.08f, GyroColor.WithAlpha(alpha));
                break;
        }
    }

    private static UIBox2 Shrink(UIBox2 rect, float by) =>
        new(rect.Left + by, rect.Top + by, rect.Right - by, rect.Bottom - by);

    /// <summary>Unit vector on screen (Y down) for a canvas direction (north up).</summary>
    private static (float X, float Y) ScreenOffset(SubGridFabricatorDir dir) => dir switch
    {
        SubGridFabricatorDir.North => (0f, -1f),
        SubGridFabricatorDir.East => (1f, 0f),
        SubGridFabricatorDir.South => (0f, 1f),
        _ => (-1f, 0f),
    };

    private static readonly Vector2[] TriangleBuffer = new Vector2[3];

    private static void DrawArrow(DrawingHandleScreen handle, Vector2 centre, SubGridFabricatorDir dir, float length, Color color)
    {
        var (ox, oy) = ScreenOffset(dir);
        var fwd = new Vector2(ox, oy);
        var side = new Vector2(-oy, ox);
        var tip = centre + fwd * (length * 0.75f);
        var baseC = centre + fwd * (length * 0.05f);
        // No stackalloc: the client sandbox rejects unverifiable IL.
        TriangleBuffer[0] = tip;
        TriangleBuffer[1] = baseC + side * (length * 0.45f);
        TriangleBuffer[2] = baseC - side * (length * 0.45f);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, TriangleBuffer, color);
    }
}
