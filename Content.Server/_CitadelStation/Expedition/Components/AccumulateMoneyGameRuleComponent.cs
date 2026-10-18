using Content.Server._CitadelStation.Expedition.Systems;
using Content.Shared.Storage;

namespace Content.Server._CitadelStation.Expedition.Components;

[RegisterComponent, Access(typeof(ExpeditionSystem))]
public sealed partial class AccumulateMoneyGameRuleComponent : Component {
    [DataField(required: true)]
    public float requiredMoney = 0.0f;

}
