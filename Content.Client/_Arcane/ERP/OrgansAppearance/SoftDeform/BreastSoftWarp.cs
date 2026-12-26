using System.Numerics;
using Robust.Client.Utility;
using Robust.Shared.Graphics.RSI;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._Arcane.ERP.OrgansAppearance.SoftDeform;

/// <summary>
/// Rasterizes a deformed 32×32 breast mesh from four skin weights.
/// Principle adapted from Body Soft Physics by SANGUO / Sideria
/// (https://github.com/sanguodxj-byte/Bodyphysics). The RimWorld mesh runtime
/// is not copied. See docs/soft-body-deform/ATTRIBUTION.md.
/// </summary>
internal static class BreastSoftWarp
{
    public const int FrameSize = 32;
    private const int VertexStride = FrameSize + 1;

    public static void Warp(
        Image<Rgba32> sheet,
        RsiDirection dir,
        in BreastSoftEnvelope envelope,
        in BreastSoftPose pose,
        Image<Rgba32> dest)
    {
        var originX = ((int) dir % 2) * FrameSize;
        var originY = ((int) dir / 2) * FrameSize;
        var sheetSpan = sheet.GetPixelSpan();
        var destSpan = dest.GetPixelSpan();
        var sheetWidth = sheet.Width;

        var positions = new Vector2[VertexStride * VertexStride];
        for (var vy = 0; vy <= FrameSize; vy++)
        {
            for (var vx = 0; vx <= FrameSize; vx++)
            {
                Displacement(envelope, pose, dir, vx, vy, out var dx, out var dy);
                positions[vy * VertexStride + vx] = new Vector2(vx + dx, vy + dy);
            }
        }

        destSpan.Clear();

        for (var y = 0; y < FrameSize; y++)
        {
            for (var x = 0; x < FrameSize; x++)
            {
                var i00 = y * VertexStride + x;
                var i10 = i00 + 1;
                var i01 = i00 + VertexStride;
                var i11 = i01 + 1;
                Raster(sheetSpan, sheetWidth, originX, originY, destSpan,
                    positions[i00], positions[i10], positions[i01],
                    new Vector2(x, y), new Vector2(x + 1, y), new Vector2(x, y + 1));
                Raster(sheetSpan, sheetWidth, originX, originY, destSpan,
                    positions[i10], positions[i11], positions[i01],
                    new Vector2(x + 1, y), new Vector2(x + 1, y + 1), new Vector2(x, y + 1));
            }
        }

        FillHoles(destSpan, envelope, dir);
    }

    private static void FillHoles(Span<Rgba32> dest, in BreastSoftEnvelope envelope, RsiDirection dir)
    {
        var filled = new Rgba32[FrameSize * FrameSize];
        dest.CopyTo(filled);
        // South keeps the earlier hole fill. Side views stay inside the breast.
        var pad = dir == RsiDirection.South ? 1f : 0f;

        for (var y = 0; y < FrameSize; y++)
        {
            for (var x = 0; x < FrameSize; x++)
            {
                // A jumpsuit sheet has its own gaps. Only close holes the breast warp opened.
                if (x < envelope.XMin - pad || x > envelope.XMax + pad ||
                    y < envelope.YMin - pad || y > envelope.YMax + pad)
                    continue;

                if (dest[y * FrameSize + x].A != 0)
                    continue;

                var opaque = 0;
                Rgba32 sample = default;
                TryNeighbor(dest, x - 1, y, ref opaque, ref sample);
                TryNeighbor(dest, x + 1, y, ref opaque, ref sample);
                TryNeighbor(dest, x, y - 1, ref opaque, ref sample);
                TryNeighbor(dest, x, y + 1, ref opaque, ref sample);
                if (opaque >= 3)
                    filled[y * FrameSize + x] = sample;
            }
        }

        filled.CopyTo(dest);
    }

    private static void TryNeighbor(Span<Rgba32> dest, int x, int y, ref int opaque, ref Rgba32 sample)
    {
        if ((uint) x >= FrameSize || (uint) y >= FrameSize)
            return;

        var pixel = dest[y * FrameSize + x];
        if (pixel.A == 0)
            return;

        opaque++;
        sample = pixel;
    }

    private static void Raster(
        Span<Rgba32> sheet,
        int sheetWidth,
        int originX,
        int originY,
        Span<Rgba32> dest,
        Vector2 p0,
        Vector2 p1,
        Vector2 p2,
        Vector2 uv0,
        Vector2 uv1,
        Vector2 uv2)
    {
        var minX = Math.Max(0, (int) MathF.Floor(MathF.Min(p0.X, MathF.Min(p1.X, p2.X))));
        var maxX = Math.Min(FrameSize - 1, (int) MathF.Ceiling(MathF.Max(p0.X, MathF.Max(p1.X, p2.X))));
        var minY = Math.Max(0, (int) MathF.Floor(MathF.Min(p0.Y, MathF.Min(p1.Y, p2.Y))));
        var maxY = Math.Min(FrameSize - 1, (int) MathF.Ceiling(MathF.Max(p0.Y, MathF.Max(p1.Y, p2.Y))));
        if (minX > maxX || minY > maxY)
            return;

        var denom = (p1.Y - p2.Y) * (p0.X - p2.X) + (p2.X - p1.X) * (p0.Y - p2.Y);
        if (MathF.Abs(denom) < 0.00001f)
            return;

        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                var px = x + 0.5f;
                var py = y + 0.5f;
                var w0 = ((p1.Y - p2.Y) * (px - p2.X) + (p2.X - p1.X) * (py - p2.Y)) / denom;
                var w1 = ((p2.Y - p0.Y) * (px - p2.X) + (p0.X - p2.X) * (py - p2.Y)) / denom;
                var w2 = 1f - w0 - w1;
                if (w0 < -0.001f || w1 < -0.001f || w2 < -0.001f)
                    continue;

                var u = uv0.X * w0 + uv1.X * w1 + uv2.X * w2;
                var v = uv0.Y * w0 + uv1.Y * w1 + uv2.Y * w2;
                var sx = Math.Clamp((int) MathF.Floor(u), 0, FrameSize - 1);
                var sy = Math.Clamp((int) MathF.Floor(v), 0, FrameSize - 1);
                var sample = sheet[(originY + sy) * sheetWidth + originX + sx];
                if (sample.A != 0)
                    dest[y * FrameSize + x] = sample;
            }
        }
    }

    private static void Displacement(
        in BreastSoftEnvelope envelope,
        in BreastSoftPose pose,
        RsiDirection dir,
        float px,
        float py,
        out float dx,
        out float dy)
    {
        dx = 0f;
        dy = 0f;
        if (!envelope.HasSilhouette)
            return;

        Weights(envelope, dir, px, py, out var wLeftRoot, out var wLeftTip, out var wRightRoot, out var wRightTip);

        if (dir == RsiDirection.South)
        {
            Accumulate(
                px, py, envelope.LeftPivot,
                wLeftRoot, wLeftTip,
                pose.LeftRoot, pose.LeftTip,
                pose.LeftRollRad, pose.LeftSquash,
                ref dx, ref dy);

            Accumulate(
                px, py, envelope.RightPivot,
                wRightRoot, wRightTip,
                pose.RightRoot, pose.RightTip,
                pose.RightRollRad, pose.RightSquash,
                ref dx, ref dy);

            var cleavage = MathF.Abs(px - envelope.CleavageX);
            dx *= SmoothStep(0f, 1.15f, cleavage);
            return;
        }
        else if (dir == RsiDirection.East)
        {
            Accumulate(
                px, py, envelope.SidePivot,
                wRightRoot, wRightTip,
                pose.RightRoot, pose.RightTip,
                pose.RightRollRad, pose.RightSquash,
                ref dx, ref dy);
        }
        else
        {
            Accumulate(
                px, py, envelope.SidePivot,
                wLeftRoot, wLeftTip,
                pose.LeftRoot, pose.LeftTip,
                pose.LeftRollRad, pose.LeftSquash,
                ref dx, ref dy);
        }

        // The jumpsuit sheet also holds the arms and torso. Motion stays inside
        // the breast, and the front edge stays on the chest so the silhouette
        // does not slide onto the arms.
        PinToChest(envelope, dir, px, py, ref dx, ref dy);
    }

    private static void PinToChest(
        in BreastSoftEnvelope envelope,
        RsiDirection dir,
        float px,
        float py,
        ref float dx,
        ref float dy)
    {
        // The chest wall stays held. The tip edge stays free: west tip sits on
        // XMin and east tip sits on XMax, and pinning that edge froze the turn.
        if (dir == RsiDirection.East)
        {
            if (px <= envelope.XMin || py <= envelope.YMin || py >= envelope.YMax)
            {
                dx = 0f;
                dy = 0f;
                return;
            }
        }
        else if (px >= envelope.XMax || py <= envelope.YMin || py >= envelope.YMax)
        {
            dx = 0f;
            dy = 0f;
            return;
        }

        var wall = dir == RsiDirection.East
            ? px - envelope.WallX
            : envelope.WallX - px;
        var wallPin = SmoothStep(0f, 0.9f, wall);
        dx *= wallPin;
        dy *= wallPin;
    }

    private static void Accumulate(
        float px,
        float py,
        Vector2 pivot,
        float wRoot,
        float wTip,
        Vector2 root,
        Vector2 tip,
        float rollRad,
        float squash,
        ref float dx,
        ref float dy)
    {
        var weight = wRoot + wTip;
        if (weight <= 0f)
            return;

        AccumulateTravel(wRoot, wTip, root, tip, ref dx, ref dy);
        AccumulateShape(px, py, pivot, weight, rollRad, squash, ref dx, ref dy);
    }

    private static void AccumulateTravel(
        float wRoot,
        float wTip,
        Vector2 root,
        Vector2 tip,
        ref float dx,
        ref float dy)
    {
        dx += wRoot * root.X + wTip * tip.X;
        dy += wRoot * root.Y + wTip * tip.Y;
    }

    private static void AccumulateShape(
        float px,
        float py,
        Vector2 pivot,
        float weight,
        float rollRad,
        float squash,
        ref float dx,
        ref float dy)
    {
        if (weight <= 0f)
            return;

        if (rollRad != 0f)
        {
            var rx = px - pivot.X;
            var ry = py - pivot.Y;
            var cos = MathF.Cos(rollRad);
            var sin = MathF.Sin(rollRad);
            dx += weight * (cos * rx - sin * ry - rx);
            dy += weight * (sin * rx + cos * ry - ry);
        }

        if (squash != 0f)
            dx += (px - pivot.X) * (squash * 0.14f * weight);
    }

    private static void Weights(
        in BreastSoftEnvelope envelope,
        RsiDirection dir,
        float px,
        float py,
        out float wLeftRoot,
        out float wLeftTip,
        out float wRightRoot,
        out float wRightTip)
    {
        wLeftRoot = wLeftTip = wRightRoot = wRightTip = 0f;
        float envelopeWeight;
        if (dir == RsiDirection.South)
        {
            envelopeWeight = Fade(px, envelope.XMin, envelope.XMax) * Fade(py, envelope.YMin, envelope.YMax);
        }
        else
        {
            // Side views stay inside the breast so the jumpsuit arms do not move.
            if (px < envelope.XMin || px > envelope.XMax || py < envelope.YMin || py > envelope.YMax)
                return;
            envelopeWeight = 1f;
        }

        if (envelopeWeight <= 0f)
            return;

        if (dir == RsiDirection.South)
        {
            var leftShare = 1f - SmoothStep(envelope.CleavageX - 0.7f, envelope.CleavageX + 0.7f, px);
            var tip = Saturate((py - envelope.RootY) / MathF.Max(0.001f, envelope.TipY - envelope.RootY));
            wLeftRoot = envelopeWeight * leftShare * (1f - tip);
            wLeftTip = envelopeWeight * leftShare * tip;
            wRightRoot = envelopeWeight * (1f - leftShare) * (1f - tip);
            wRightTip = envelopeWeight * (1f - leftShare) * tip;
            return;
        }

        float along;
        if (dir == RsiDirection.East)
            along = Saturate((px - envelope.WallX) / MathF.Max(0.001f, envelope.TipX - envelope.WallX));
        else
            along = Saturate((envelope.WallX - px) / MathF.Max(0.001f, envelope.WallX - envelope.TipX));

        var root = 1f - along;
        var tipW = along;
        if (dir == RsiDirection.East)
        {
            wRightRoot = root;
            wRightTip = tipW;
        }
        else
        {
            wLeftRoot = root;
            wLeftTip = tipW;
        }
    }

    private static float Fade(float value, float min, float max)
    {
        const float edgePad = 1.2f;
        if (value <= min - edgePad || value >= max + edgePad)
            return 0f;
        if (value >= min && value <= max)
            return 1f;
        if (value < min)
            return (value - (min - edgePad)) / edgePad;
        return (max + edgePad - value) / edgePad;
    }

    private static float SmoothStep(float edge0, float edge1, float value)
    {
        var t = Saturate((value - edge0) / MathF.Max(0.0001f, edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private static float Saturate(float value) => Math.Clamp(value, 0f, 1f);
}
