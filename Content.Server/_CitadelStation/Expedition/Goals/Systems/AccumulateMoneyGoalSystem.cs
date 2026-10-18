using Content.Server._CitadelStation.Expedition.Goals.Components;
using Content.Shared._NF.Bank.Events;
using Content.Shared._CitadelStation.Expedition.Interfaces;

namespace Content.Server._CitadelStation.Expedition.Goals.Systems;
public sealed partial class AccumulateMoneyGoalSystem : EntitySystem, IExpeditionGoal
{
    private readonly ISawmill _saw = default!;

    public AccumulateMoneyGoalSystem()
    {
        _saw = Logger.GetSawmill("accMoneyGoal");
    }

    public override void Initialize()
    {
        base.Initialize();
        _saw.Debug("Money goal tracking system successfully started");
    }

    public float goalCompletion()
    {
        return 1.0f;
    }
}
