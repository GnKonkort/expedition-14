using Content.Server._CitadelStation.Expedition.Systems;
using Content.Shared.Storage;

namespace Content.Server._CitadelStation.Expedition.Components;

[RegisterComponent, Access(typeof(ExpeditionSystem))]
public sealed partial class ExpeditionRuleComponent : Component {

    [DataField(required: true)]
    public List<EntitySpawnEntry> RulesToSpawn;

    [DataField]
    public string? ExpeditionName;
}
