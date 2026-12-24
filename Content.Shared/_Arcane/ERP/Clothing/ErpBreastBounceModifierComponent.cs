using Robust.Shared.GameStates;

namespace Content.Shared._Arcane.ERP.Clothing;

/// <summary>
/// Worn item modifier for breast bounce. Hang this on clothing, armor, or any
/// inventory item. The strongest suppression among worn items wins.
/// </summary>
/// <example>
/// Full disable:
/// <code>
/// - type: ErpBreastBounceModifier
/// </code>
/// Partial dampening:
/// <code>
/// - type: ErpBreastBounceModifier
///   multiplier: 0.35
/// </code>
/// </example>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ErpBreastBounceModifierComponent : Component
{
    /// <summary>
    /// Bounce scale while this item is worn. 0 disables bounce, 1 leaves it unchanged,
    /// values in between dampen it.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Multiplier = 0f;
}
