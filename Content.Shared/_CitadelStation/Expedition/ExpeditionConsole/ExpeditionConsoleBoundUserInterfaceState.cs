
using Content.Shared._CitadelStation.Expedition.Records;
using Robust.Shared.Serialization;

namespace Content.Shared._CitadelStation.Expedition.ExpeditionConsole;

[NetSerializable, Serializable]
public sealed class ExpeditionConsoleBoundUserInterfaceState : BoundUserInterfaceState
{
    public readonly List<ExpeditionGoalCompletion> Goals;
    public readonly string? ExpeditionName;
    public ExpeditionConsoleBoundUserInterfaceState(string expeditionName, List<ExpeditionGoalCompletion> goals)
    {
        ExpeditionName = expeditionName;
        Goals = goals;
    }
}
