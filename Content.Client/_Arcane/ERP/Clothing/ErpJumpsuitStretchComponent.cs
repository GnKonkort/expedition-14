using Robust.Shared.Utility;

namespace Content.Client._Arcane.ERP.Clothing;

/// <summary>
/// Jumpsuit stretch: the worn suit sheet includes the breast cloth, and bounce warps that sheet.
/// </summary>
[RegisterComponent]
public sealed partial class ErpJumpsuitStretchComponent : Component
{
    public const string BounceLayerKey = "erp_jumpsuit_breasts";

    /// <summary>Jumpsuit layer keys that carry the stretched suit sheet.</summary>
    public List<string> LayerKeys = [];

    /// <summary>Layer whose breast region is mesh-deformed.</summary>
    public string? BounceLayerKeyActive;

    public int BreastSize;
    public string? SourceRsiPath;
    public string? SourceState;

    /// <summary>Generated RSI with the stretched suit state equipped.</summary>
    public ResPath? GeneratedRsiPath;
}
