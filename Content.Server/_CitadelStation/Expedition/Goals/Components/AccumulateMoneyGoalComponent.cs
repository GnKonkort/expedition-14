

namespace Content.Server._CitadelStation.Expedition.Goals.Components;

[RegisterComponent]
public sealed partial class AccumulateMoneyGoalComponent : Component {

    [DataField("accumulatedAmount")]
    public float AccumulatedAmount = 0.0f;

    [DataField("requiredAmount")]
    public float RequiredAmount = 100000.0f;

    [DataField("lastUpdate")]
    public TimeSpan LastUpdate = TimeSpan.Zero;

    [DataField("updateCooldown")]
    public TimeSpan UpdateCooldown = TimeSpan.FromSeconds(1);
}
