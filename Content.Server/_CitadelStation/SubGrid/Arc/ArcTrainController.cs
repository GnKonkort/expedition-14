using Robust.Shared.Physics.Controllers;

namespace Content.Server._CitadelStation.SubGrid.Arc;

/// <summary>Runs arc trains after the physics solve so their kinematic pose is set exactly once per step.</summary>
public sealed class ArcTrainController : VirtualController
{
    [Dependency] private readonly ArcTrainSystem _trains = default!;

    public override void UpdateAfterSolve(bool prediction, float frameTime)
    {
        base.UpdateAfterSolve(prediction, frameTime);
        if (prediction)
            return;

        _trains.Tick(frameTime);
    }
}
