using Robust.Shared.Utility;

namespace Content.Client._Arcane.ERP.Clothing;

/// <summary>
/// Jumpsuit stretch: the body suit stays put, and breast cloth is a sibling overlay
/// so bounce can sway that overlay without moving arms or the torso.
/// </summary>
[RegisterComponent]
public sealed partial class ErpJumpsuitStretchComponent : Component
{
    public const string BounceLayerKey = "erp_jumpsuit_breasts";

    /// <summary>Jumpsuit layer keys that carry the stretched suit sheet.</summary>
    public List<string> LayerKeys = [];

    /// <summary>Breast-cloth overlay that bounce moves.</summary>
    public string? BounceLayerKeyActive;

    public int BreastSize;
    public string? SourceRsiPath;
    public string? SourceState;

    /// <summary>Generated RSI with the stretched suit state equipped.</summary>
    public ResPath? GeneratedRsiPath;
}
