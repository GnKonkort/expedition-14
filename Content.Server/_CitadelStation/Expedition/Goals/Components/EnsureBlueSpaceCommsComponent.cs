namespace Content.Server._CitadelStation.Expedition.Goals.Components;

[RegisterComponent]
public sealed partial class EnsureBlueSpaceCommsComponent : Component {

    [DataField("requiredBluespaceCommunicators")]
    public int requiredBluespaceComms = 3;
}
