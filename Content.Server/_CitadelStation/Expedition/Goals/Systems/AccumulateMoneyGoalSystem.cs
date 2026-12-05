using Content.Server._CitadelStation.Expedition.Goals.Components;
using Content.Shared._NF.Bank.Events;
using Content.Shared._CitadelStation.Expedition.Interfaces;
using Content.Shared.EntityEffects.Effects;
using Content.Shared.GameTicking.Components;
using Content.Server.Spawners.Components;
using Content.Server.Destructible.Thresholds.Triggers;
using Content.Shared._CitadelStation.Expedition.Components;

namespace Content.Server._CitadelStation.Expedition.Goals.Systems;
public sealed partial class AccumulateMoneyGoalSystem : EntitySystem, IExpeditionGoal
{
    private readonly ISawmill _saw = default!;

    private const float UpdateTime = 1.0f;
    private float _updateTimer;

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

        _updateTimer += frameTime;

        //_saw.Debug($"_updateTimer = {_updateTimer}");

        if (_updateTimer < UpdateTime)
            return;

        _updateTimer -= UpdateTime;

        var gamerule = EntityQueryEnumerator<AccumulateMoneyGoalComponent, ExpeditionGoalMetadataComponent>();

        while (gamerule.MoveNext(out var _, out var _, out var expeditionGoalMetadata))
        {
            expeditionGoalMetadata.completion = this.goalCompletion();
        }
    }

    public void AdjustMoney(float cashAmount) {
        var query = EntityQueryEnumerator<ActiveGameRuleComponent, AccumulateMoneyGoalComponent>();
        while (query.MoveNext(out _, out _, out var accumulateMoney)) {
            accumulateMoney.AccumulatedAmount += cashAmount;
        }
    }

    public float goalCompletion()
    {
        return 1.0f;
    }
}
