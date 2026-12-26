using Robust.Shared.Serialization;

namespace Content.Shared._Arcane.ERP.Preferences;

/// <summary>
/// Client-side breast jiggle settings stored on <see cref="ErpOrganPreferences"/>.
/// </summary>
[DataDefinition]
[Serializable, NetSerializable]
public sealed partial class BreastBouncePreferences
{
    public const float DefaultBounce = 0.35f;
    public const float DefaultSideBounce = 0.25f;

    /// <summary>Current default bounce is the ceiling. The slider cannot go higher.</summary>
    public const float MaxBounce = DefaultBounce;

    /// <summary>Current default side sway is the ceiling. The slider cannot go higher.</summary>
    public const float MaxSideBounce = DefaultSideBounce;

    /// <summary>Side sway at its ceiling reads as 75% of the bounce ceiling.</summary>
    public const float SideDisplayCeiling = 0.75f;

    /// <summary>Master toggle for movement bounce.</summary>
    [DataField]
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// When true, bounce also drives the stretched jumpsuit cloth overlay.
    /// Forced off under armor/hardsuits and worn ErpBreastBounceDisable items.
    /// </summary>
    [DataField]
    public bool EnabledInJumpsuit { get; set; } = true;

    /// <summary>Vertical springiness while moving (0 = subtle, <see cref="MaxBounce"/> = maximum).</summary>
    [DataField]
    public float Bounce { get; set; } = DefaultBounce;

    /// <summary>Side-to-side sway while moving (0 = none, <see cref="MaxSideBounce"/> = maximum).</summary>
    [DataField]
    public float SideBounce { get; set; } = DefaultSideBounce;

    /// <summary>
    /// When true, both breasts share one oscillator.
    /// When false, two phases produce slight asymmetry (front view).
    /// </summary>
    [DataField]
    public bool Synchronized { get; set; } = true;

    public BreastBouncePreferences Clone() => new()
    {
        Enabled = Enabled,
        EnabledInJumpsuit = EnabledInJumpsuit,
        Bounce = Bounce,
        SideBounce = SideBounce,
        Synchronized = Synchronized,
    };

    public bool MemberwiseEquals(BreastBouncePreferences? other)
    {
        if (other == null)
            return false;

        return Enabled == other.Enabled
               && EnabledInJumpsuit == other.EnabledInJumpsuit
               && Math.Abs(Bounce - other.Bounce) < 0.001f
               && Math.Abs(SideBounce - other.SideBounce) < 0.001f
               && Synchronized == other.Synchronized;
    }

    public static BreastBouncePreferences Normalize(BreastBouncePreferences? input)
    {
        var src = input ?? new BreastBouncePreferences();
        return new BreastBouncePreferences
        {
            Enabled = src.Enabled,
            EnabledInJumpsuit = src.EnabledInJumpsuit,
            Bounce = Math.Clamp(float.IsFinite(src.Bounce) ? src.Bounce : DefaultBounce, 0f, MaxBounce),
            SideBounce = Math.Clamp(float.IsFinite(src.SideBounce) ? src.SideBounce : DefaultSideBounce, 0f, MaxSideBounce),
            Synchronized = src.Synchronized,
        };
    }

    public static int BouncePercent(float bounce)
    {
        var clamped = Math.Clamp(float.IsFinite(bounce) ? bounce : DefaultBounce, 0f, MaxBounce);
        return (int) MathF.Round(clamped / MaxBounce * 100f);
    }

    public static int SideBouncePercent(float sideBounce)
    {
        var clamped = Math.Clamp(float.IsFinite(sideBounce) ? sideBounce : DefaultSideBounce, 0f, MaxSideBounce);
        return (int) MathF.Round(clamped / MaxSideBounce * SideDisplayCeiling * 100f);
    }

    /// <summary>
    /// Slider fraction mapped so the current ceiling stays the approved strength,
    /// while 1% and 5% no longer sit on the same floor. Square root lifts the low
    /// end enough for a small on-screen difference without raising the top.
    /// </summary>
    public static float Strength(float value, float max)
    {
        if (max <= 0f || !float.IsFinite(value))
            return 0f;

        var frac = Math.Clamp(value / max, 0f, 1f);
        return frac <= 0f ? 0f : MathF.Sqrt(frac);
    }
}
