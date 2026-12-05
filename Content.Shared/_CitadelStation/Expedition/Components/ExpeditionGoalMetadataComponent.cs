using Robust.Shared.Utility;

namespace Content.Shared._CitadelStation.Expedition.Components;

[RegisterComponent]
public sealed partial class ExpeditionGoalMetadataComponent : Component
{
    [DataField]
    public string GoalName = "Разраб забыл сменить название, дайте ему пизды";

    [DataField]
    public string GoalDescription = "Разраб забыл сменить описание, дайте ему пизды";

    [DataField("completion")]
    public float completion = 0.0f;

    [DataField("icon")]
    public SpriteSpecifier icon = default!;
}
