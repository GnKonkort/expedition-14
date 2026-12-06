using Content.Server._CitadelStation.Expedition.Goals.Components;
using Content.Shared._NF.Bank.Events;
using Content.Shared._CitadelStation.Expedition.Interfaces;
using Content.Shared.EntityEffects.Effects;
using Content.Shared.GameTicking.Components;
using Content.Server.Spawners.Components;
using Content.Server.Destructible.Thresholds.Triggers;
using Content.Shared._CitadelStation.Expedition.Components;
using Robust.Shared.Timing;

namespace Content.Server._CitadelStation.Expedition.Goals.Systems;
public sealed partial class AccumulateMoneyGoalSystem : EntitySystem, IExpeditionGoal
{
    private readonly ISawmill _saw = default!;
    [Dependency] private IGameTiming _timing = default!;

    public AccumulateMoneyGoalSystem()
    {
        _saw = Logger.GetSawmill("accMoneyGoal");
    }

    public override void Initialize()
    {
        base.Initialize();
        _saw.Debug("Money goal tracking system successfully started");
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

    }

    public void AdjustMoney(float cashAmount) {
        var query = EntityQueryEnumerator<ActiveGameRuleComponent, AccumulateMoneyGoalComponent>();
        while (query.MoveNext(out _, out _, out var accumulateMoney)) {
            accumulateMoney.AccumulatedAmount += cashAmount;
        }

        var gamerule = EntityQueryEnumerator<AccumulateMoneyGoalComponent, ExpeditionGoalMetadataComponent>();

        while (gamerule.MoveNext(out var _, out var _, out var expeditionGoalMetadata))
        {
            if (_timing.CurTime < expeditionGoalMetadata.NextUpdate)
                continue;

            _saw.Debug("Updating system state");

            expeditionGoalMetadata.NextUpdate += expeditionGoalMetadata.UpdateInterval;
            expeditionGoalMetadata.completion = this.goalCompletion();
        }
    }

    public float goalCompletion()
    {
        return 1.0f;
    }
}
