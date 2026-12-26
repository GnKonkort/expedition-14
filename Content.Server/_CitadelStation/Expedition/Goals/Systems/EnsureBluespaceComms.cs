
using Content.Server._CitadelStation.Expedition.Goals.Components;
using Content.Shared._CitadelStation.Expedition.Components;
using Content.Shared._CitadelStation.Expedition.Interfaces;
using Robust.Shared.Timing;

namespace Content.Server._CitadelStation.Expedition.Goals.Systems;
public sealed partial class EnsureBluespaceComms : EntitySystem, IExpeditionGoal
{
    private readonly ISawmill _saw = default!;
    [Dependency] private IGameTiming _timing = default!;
    public EnsureBluespaceComms()
    {
        _saw = Logger.GetSawmill("accMoneyGoal");
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var gamerule = EntityQueryEnumerator<EnsureBlueSpaceCommsComponent, ExpeditionGoalMetadataComponent>();

        while (gamerule.MoveNext(out var _, out var _, out var expeditionGoalMetadata))
        {
            if (_timing.CurTime < expeditionGoalMetadata.NextUpdate)
                continue;

            expeditionGoalMetadata.NextUpdate += expeditionGoalMetadata.UpdateInterval;
            expeditionGoalMetadata.completion = this.goalCompletion();
        }
    }

    public float goalCompletion()
    {
        return 1.0f;
    }

    public override void Initialize()
    {
        base.Initialize();
        _saw.Debug("Goal to ensure bluespace comms presence successfully activated");
    }
}
