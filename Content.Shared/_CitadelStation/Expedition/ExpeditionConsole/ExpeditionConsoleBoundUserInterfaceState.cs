
using Content.Shared._CitadelStation.Expedition.Records;
using Robust.Shared.Serialization;

namespace Content.Shared._CitadelStation.Expedition.ExpeditionConsole;

[NetSerializable, Serializable]
public sealed class ExpeditionConsoleBoundUserInterfaceState : BoundUserInterfaceState
{
    public readonly List<ExpeditionGoalCompletion> Goals;
    public ExpeditionConsoleBoundUserInterfaceState(List<ExpeditionGoalCompletion> goals)
    {
        Goals = goals;
    }
}
