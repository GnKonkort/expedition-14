using System.Numerics;

namespace Content.Client._Arcane.ERP.OrgansAppearance.SoftDeform;

/// <summary>
/// Root/tip offsets in breast-sprite pixels. +X is right, +Y is down.
/// Principle adapted from Body Soft Physics by SANGUO / Sideria
/// (https://github.com/sanguodxj-byte/Bodyphysics). See docs/soft-body-deform/ATTRIBUTION.md.
/// </summary>
internal struct BreastSoftPose
{
    public Vector2 LeftRoot;
    public Vector2 LeftTip;
    public Vector2 RightRoot;
    public Vector2 RightTip;
    public float LeftRollRad;
    public float RightRollRad;
    public float LeftSquash;
    public float RightSquash;
    public bool South;

    public readonly float Magnitude =>
        LeftRoot.Length() + LeftTip.Length() + RightRoot.Length() + RightTip.Length()
        + MathF.Abs(LeftRollRad) + MathF.Abs(RightRollRad)
        + MathF.Abs(LeftSquash) + MathF.Abs(RightSquash);
}
