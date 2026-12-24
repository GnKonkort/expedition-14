using System.Numerics;
using Robust.Client.Utility;
using Robust.Shared.Graphics.RSI;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._Arcane.ERP.OrgansAppearance.SoftDeform;

/// <summary>
/// Soft-chest UV envelopes for the human breast RSI.
/// Principle adapted from Body Soft Physics by SANGUO / Sideria
/// (https://github.com/sanguodxj-byte/Bodyphysics). No license was granted;
/// RimWorld profiles are not copied. See docs/soft-body-deform/ATTRIBUTION.md.
/// </summary>
internal readonly struct BreastSoftEnvelope
{
    public readonly bool HasSilhouette;
    public readonly float XMin;
    public readonly float XMax;
    public readonly float YMin;
    public readonly float YMax;
    public readonly float CleavageX;
    public readonly float RootY;
    public readonly float TipY;
    public readonly float WallX;
    public readonly float TipX;
    public readonly Vector2 LeftPivot;
    public readonly Vector2 RightPivot;
    public readonly Vector2 SidePivot;

    public BreastSoftEnvelope(
        bool hasSilhouette,
        float xMin,
        float xMax,
        float yMin,
        float yMax,
        float cleavageX,
        float rootY,
        float tipY,
        float wallX,
        float tipX,
        Vector2 leftPivot,
        Vector2 rightPivot,
        Vector2 sidePivot)
    {
        HasSilhouette = hasSilhouette;
        XMin = xMin;
        XMax = xMax;
        YMin = yMin;
        YMax = yMax;
        CleavageX = cleavageX;
        RootY = rootY;
        TipY = tipY;
        WallX = wallX;
        TipX = tipX;
        LeftPivot = leftPivot;
        RightPivot = rightPivot;
        SidePivot = sidePivot;
    }

    public static bool TryGet(string state, RsiDirection dir, out BreastSoftEnvelope envelope)
    {
        envelope = default;
        if (dir == RsiDirection.North)
            return false;

        if (!TrySouth(state, out var south) || !TryEast(state, out var east))
            return false;

        envelope = dir switch
        {
            RsiDirection.South => south,
            RsiDirection.East => east,
            RsiDirection.West => MirrorEast(east),
            _ => default,
        };

        return envelope.HasSilhouette;
    }

    /// <summary>
    /// Same breast weights, expanded so a stretched jumpsuit outline stays inside the mesh.
    /// </summary>
    public BreastSoftEnvelope Expanded(float pad)
    {
        if (!HasSilhouette || pad <= 0f)
            return this;

        var xMin = MathF.Max(0f, XMin - pad);
        var xMax = MathF.Min(31f, XMax + pad);
        var yMin = MathF.Max(0f, YMin - pad);
        var yMax = MathF.Min(31f, YMax + pad);
        var tipY = MathF.Min(31.5f, TipY + pad);
        var rootY = MathF.Max(0f, RootY - pad * 0.25f);
        var left = new Vector2(LeftPivot.X, rootY);
        var right = new Vector2(RightPivot.X, rootY);
        var wall = WallX;
        var tipX = TipX;
        if (TipX > WallX)
        {
            wall = MathF.Max(0f, WallX - pad);
            tipX = MathF.Min(31.5f, TipX + pad);
        }
        else if (TipX < WallX)
        {
            wall = MathF.Min(31f, WallX + pad);
            tipX = MathF.Max(-0.5f, TipX - pad);
        }

        return new BreastSoftEnvelope(
            true, xMin, xMax, yMin, yMax, CleavageX, rootY, tipY,
            wall, tipX, left, right, SidePivot);
    }

    /// <summary>
    /// Builds an envelope from the opaque silhouette of a generated clothing overlay.
    /// </summary>
    public static bool TryFromSheet(Image<Rgba32> sheet, RsiDirection dir, out BreastSoftEnvelope envelope)
    {
        envelope = default;
        if (dir == RsiDirection.North || sheet.Width < 64 || sheet.Height < 64)
            return false;

        const int frame = 32;
        var originX = ((int) dir % 2) * frame;
        var originY = ((int) dir / 2) * frame;
        var span = sheet.GetPixelSpan();
        var width = sheet.Width;
        var minX = frame;
        var minY = frame;
        var maxX = -1;
        var maxY = -1;

        for (var y = 0; y < frame; y++)
        {
            for (var x = 0; x < frame; x++)
            {
                if (span[(originY + y) * width + originX + x].A <= 10)
                    continue;

                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
            }
        }

        if (maxX < minX || maxY < minY)
            return false;

        envelope = dir switch
        {
            RsiDirection.South => SouthMeasured(MathF.Max(0f, minX - 0.5f), MathF.Min(31f, maxX + 0.5f), MathF.Max(0f, minY - 0.5f), MathF.Min(31f, maxY + 0.5f)),
            RsiDirection.East => East(MathF.Max(0f, minX - 0.5f), MathF.Min(31f, maxX + 0.5f), MathF.Max(0f, minY - 0.5f), MathF.Min(31f, maxY + 0.5f), maxX + 0.2f),
            RsiDirection.West => West(MathF.Max(0f, minX - 0.5f), MathF.Min(31f, maxX + 0.5f), MathF.Max(0f, minY - 0.5f), MathF.Min(31f, maxY + 0.5f), minX - 0.2f),
            _ => default,
        };

        return envelope.HasSilhouette;
    }

    private static bool TrySouth(string state, out BreastSoftEnvelope envelope)
    {
        envelope = state switch
        {
            "aa" or "b" or "c" => South(11f, 19f, 12f, 16f, 16.2f),
            "d" => South(10f, 20f, 12f, 17f, 17.2f),
            _ => default,
        };
        return envelope.HasSilhouette;
    }

    private static bool TryEast(string state, out BreastSoftEnvelope envelope)
    {
        envelope = state switch
        {
            "aa" => East(16f, 19f, 11f, 16f, 19.2f),
            "b" or "c" => East(16f, 20f, 11f, 16f, 20.2f),
            "d" => East(16f, 21f, 11f, 17f, 21.2f),
            _ => default,
        };
        return envelope.HasSilhouette;
    }

    private static BreastSoftEnvelope South(float xMin, float xMax, float yMin, float yMax, float tipY)
        => SouthMeasured(xMin, xMax, yMin, yMax, tipY, 15f);

    private static BreastSoftEnvelope SouthMeasured(float xMin, float xMax, float yMin, float yMax, float? tipY = null, float? cleavageX = null)
    {
        var cleavage = cleavageX ?? (xMin + xMax) * 0.5f;
        var tip = tipY ?? yMax + 0.2f;
        var rootY = yMin + 0.3f;
        var leftPivot = new Vector2((xMin + cleavage) * 0.5f, rootY);
        var rightPivot = new Vector2((cleavage + xMax) * 0.5f, rootY);
        return new BreastSoftEnvelope(
            true, xMin, xMax, yMin, yMax, cleavage, rootY, tip,
            0f, 0f, leftPivot, rightPivot, default);
    }

    private static BreastSoftEnvelope East(float xMin, float xMax, float yMin, float yMax, float tipX)
    {
        var wallX = xMin + 0.1f;
        var pivot = new Vector2(wallX + 0.2f, (yMin + yMax) * 0.5f);
        return new BreastSoftEnvelope(
            true, xMin, xMax, yMin, yMax, 15f, yMin + 0.3f, yMax + 0.2f,
            wallX, tipX, default, default, pivot);
    }

    private static BreastSoftEnvelope West(float xMin, float xMax, float yMin, float yMax, float tipX)
    {
        var wallX = xMax - 0.1f;
        var pivot = new Vector2(wallX - 0.2f, (yMin + yMax) * 0.5f);
        return new BreastSoftEnvelope(
            true, xMin, xMax, yMin, yMax, 15f, yMin + 0.3f, yMax + 0.2f,
            wallX, tipX, default, default, pivot);
    }

    private static BreastSoftEnvelope MirrorEast(BreastSoftEnvelope east)
    {
        var xMin = 31f - east.XMax;
        var xMax = 31f - east.XMin;
        var wallX = 31f - east.WallX;
        var tipX = 31f - east.TipX;
        var pivot = new Vector2(31f - east.SidePivot.X, east.SidePivot.Y);
        return new BreastSoftEnvelope(
            true, xMin, xMax, east.YMin, east.YMax, 15f, east.RootY, east.TipY,
            wallX, tipX, default, default, pivot);
    }
}
