using System;
using System.Collections.Generic;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Maths;
using System.Numerics;
using Robust.Shared.Timing;
using Content.Shared._CitadelStation.Expedition.StarNetwork.Structs;
using Robust.Shared.Input;

namespace Content.Client._CitadelStation.SolarSystem.UI;

/// <summary>
/// Renders a solar system: a central star, circular orbit guides, and planets
/// moving according to <see cref="PlanetData"/>. Supports click-to-select and
/// an optional biome filter.
/// </summary>
public sealed class SolarSystemView : Control
{
    private List<PlanetData> _planets = new();
    private Predicate<PlanetData>? _filter;
    private float _elapsed;
    private int _hoveredIndex = -1;
    private int _selectedIndex = -1;

    // Visual tuning
    private const float StarBaseRadius = 22f;
    private const float MinPlanetRadius = 3f;
    private const float Padding = 40f;           // padding around the outermost orbit
    private const float MinOrbitSpacing = 28f;   // so tiny orbits don't overlap the star
    private const int OrbitSegments = 96;

    private static readonly Color StarColor = new Color(255, 220, 120);
    private static readonly Color StarGlowColor = new Color(255, 180, 80, 90);
    private static readonly Color OrbitColor = new Color(180, 180, 220, 55);
    private static readonly Color PlanetDefault = new Color(150, 200, 255);
    private static readonly Color PlanetHover = new Color(255, 255, 180);
    private static readonly Color PlanetSelected = new Color(120, 255, 160);
    private static readonly Color SpaceColor = new Color(6, 8, 18);

    public event Action<int>? OnPlanetSelected;

    public SolarSystemView()
    {
        MouseFilter = MouseFilterMode.Stop;
    }

    public void SetPlanets(IReadOnlyList<PlanetData> planets)
    {
        _planets = new List<PlanetData>(planets);
        _selectedIndex = -1;
        _hoveredIndex = -1;
    }

    public void SetFilter(Predicate<PlanetData>? filter)
    {
        _filter = filter;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        _elapsed += args.DeltaSeconds;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        // Fill background
        handle.DrawRect(PixelSizeBox, SpaceColor);

        var center = PixelSize / 2f;

        // Always draw the star, even with no planets
        var starRadius = StarBaseRadius;
        if (_planets.Count > 0)
        {
            var (_, calculatedStarRadius, _) = ComputeLayout(center);
            starRadius = calculatedStarRadius;
        }

        // Draw star with proper colors
        DrawStar(handle, center, starRadius, StarGlowColor, StarColor);

        if (_planets.Count == 0)
            return;

        var (orbitScale, _, planetScale) = ComputeLayout(center);

        // Draw orbits first so planets sit on top
        for (var i = 0; i < _planets.Count; i++)
        {
            var p = _planets[i];
            var r = p.OrbitRadius * orbitScale + MinOrbitSpacing;
            DrawOrbit(handle, center, r, OrbitColor);
        }

        // Draw planets
        for (var i = 0; i < _planets.Count; i++)
        {
            var p = _planets[i];
            var visible = _filter == null || _filter(p);
            if (!visible)
                continue;

            var r = p.OrbitRadius * orbitScale + MinOrbitSpacing;
            var theta = p.InitialAngle + p.OrbitalSpeed * _elapsed;
            var pos = center + new Vector2(MathF.Cos(theta), MathF.Sin(theta)) * r;
            var radius = MathF.Max(MinPlanetRadius, p.Size * planetScale);

            var color = PlanetDefault;
            if (i == _selectedIndex) color = PlanetSelected;
            else if (i == _hoveredIndex) color = PlanetHover;

            DrawCircleFilled(handle, pos, radius, color);

            // Selection ring with updated signature (no thickness parameter)
            if (i == _selectedIndex)
                DrawCircleOutline(handle, pos, radius + 3f, 1.5f, PlanetSelected);
        }
    }
    private (float orbitScale, float starRadius, float planetScale) ComputeLayout(Vector2 center)
    {
        // Fit the largest orbit inside the available radius, leaving padding.
        var maxOrbit = 0f;
        var maxSize = 0f;
        foreach (var p in _planets)
        {
            if (p.OrbitRadius > maxOrbit) maxOrbit = p.OrbitRadius;
            if (p.Size > maxSize) maxSize = p.Size;
        }

        var available = MathF.Min(center.X, center.Y) - Padding - MinOrbitSpacing;
        if (available <= 0f) available = 1f;

        var orbitScale = maxOrbit > 0f ? available / maxOrbit : 1f;

        // Scale the star and planets so the biggest planet is a reasonable fraction of the view.
        var targetPlanetPx = MathF.Min(24f, available * 0.06f);
        var planetScale = maxSize > 0f ? targetPlanetPx / maxSize : 1f;
        var starRadius = MathF.Max(StarBaseRadius, targetPlanetPx * 1.4f);

        return (orbitScale, starRadius, planetScale);
    }

    private static void DrawStar(DrawingHandleScreen handle, Vector2 center, float radius, Color glowColor, Color coreColor)
    {
        // Soft glow
        DrawCircleFilled(handle, center, radius * 1.8f, glowColor);
        DrawCircleFilled(handle, center, radius, coreColor);
    }

    private static void DrawOrbit(DrawingHandleScreen handle, Vector2 center, float radius, Color color)
    {
        var prev = center + new Vector2(radius, 0f);
        for (var i = 1; i <= OrbitSegments; i++)
        {
            var a = i * MathF.Tau / OrbitSegments;
            var next = center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius;
            handle.DrawLine(prev, next, color);
            prev = next;
        }
    }
    private static void DrawCircleFilled(DrawingHandleScreen handle, Vector2 center, float radius, Color color)
    {
        // Cheap filled circle via a dense triangle fan.
        const int seg = 32;
        for (var i = 0; i < seg; i++)
        {
            var a1 = i * MathF.Tau / seg;
            var a2 = (i + 1) * MathF.Tau / seg;
            var p1 = center + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * radius;
            var p2 = center + new Vector2(MathF.Cos(a2), MathF.Sin(a2)) * radius;
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList,
                new[] { center, p1, p2 },
                color);
        }
    }

    private static void DrawCircleOutline(DrawingHandleScreen handle, Vector2 center, float radius, float thickness, Color color)
    {
        const int seg = 48;

        // Draw multiple concentric circles to simulate thickness
        for (var t = 0; t < thickness; t++)
        {
            var currentRadius = radius - (thickness / 2f) + t;
            var prev = center + new Vector2(currentRadius, 0f);

            for (var i = 1; i <= seg; i++)
            {
                var a = i * MathF.Tau / seg;
                var next = center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * currentRadius;
                handle.DrawLine(prev, next, color);
                prev = next;
            }
        }
    }

    // ----- Hit testing / input -----

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        // Convert global mouse position to local control position
        var localPos = args.RelativePixelPosition;

        _hoveredIndex = HitTest(localPos);
        DefaultCursorShape = _hoveredIndex >= 0 ? CursorShape.Hand : CursorShape.Arrow;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        // Convert global mouse position to local control position
        var localPos = args.RelativePixelPosition;

        Logger.DebugS("solar", $"MouseButtonDown: Local={localPos}");

        var idx = HitTest(localPos);
        //Logger.DebugS("solar", $"HitTest result: {idx}");

        if (idx >= 0)
        {
            _selectedIndex = idx;
            OnPlanetSelected?.Invoke(idx);
            args.Handle();
        }
    }

    private int HitTest(Vector2 localPos)
    {
        Logger.DebugS("solar", $"=== HitTest START ===");
        Logger.DebugS("solar", $"localPos={localPos}, PixelSize={PixelSize}");

        if (_planets.Count == 0)
        {
            Logger.DebugS("solar", $"No planets, returning -1");
            return -1;
        }

        var center = PixelSize / 2f;
        Logger.DebugS("solar", $"center={center}");

        var (orbitScale, _, planetScale) = ComputeLayout(center);
        Logger.DebugS("solar", $"orbitScale={orbitScale:F3}, planetScale={planetScale:F3}");
        Logger.DebugS("solar", $"_elapsed={_elapsed:F3}");

        for (var i = _planets.Count - 1; i >= 0; i--)
        {
            var p = _planets[i];

            if (_filter != null && !_filter(p))
            {
                Logger.DebugS("solar", $"Planet {i} filtered out");
                continue;
            }

            var r = p.OrbitRadius * orbitScale + MinOrbitSpacing;
            var theta = p.InitialAngle + p.OrbitalSpeed * _elapsed;
            var pos = center + new Vector2(MathF.Cos(theta), MathF.Sin(theta)) * r;
            var radius = MathF.Max(MinPlanetRadius, p.Size * planetScale);
            var hitRadius = MathF.Max(radius, 8f);

            var dist = (localPos - pos).Length();
            var distSquared = (localPos - pos).LengthSquared();
            var hitRadiusSquared = hitRadius * hitRadius;

            Logger.DebugS("solar", $"Planet {i}:");
            Logger.DebugS("solar", $"  OrbitRadius={p.OrbitRadius:F2}, scaled r={r:F2}");
            Logger.DebugS("solar", $"  InitialAngle={p.InitialAngle:F3}, OrbitalSpeed={p.OrbitalSpeed:F3}");
            Logger.DebugS("solar", $"  theta={theta:F3}");
            Logger.DebugS("solar", $"  pos={pos:F2}");
            Logger.DebugS("solar", $"  radius={radius:F2}, hitRadius={hitRadius:F2}");
            Logger.DebugS("solar", $"  dist={dist:F2}, distSquared={distSquared:F2}, hitRadiusSquared={hitRadiusSquared:F2}");
            Logger.DebugS("solar", $"  hit={distSquared <= hitRadiusSquared}");

            if (distSquared <= hitRadiusSquared)
            {
                Logger.DebugS("solar", $"=== HitTest SUCCESS: planet {i} ===");
                return i;
            }
        }

        Logger.DebugS("solar", $"=== HitTest FAIL: no planet hit ===");
        return -1;
    }

}
