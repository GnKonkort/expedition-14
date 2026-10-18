
using Content.Shared._CitadelStation.Expedition.Interfaces;

namespace Content.Server._CitadelStation.Expedition.Goals.Systems;
public sealed partial class EnsureBluespaceComms : EntitySystem, IExpeditionGoal
{

    private readonly ISawmill _saw = default!;
    public EnsureBluespaceComms()
    {
        _saw = Logger.GetSawmill("accMoneyGoal");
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
