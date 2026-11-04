using Content.Shared._CitadelStation.SubGrid.Arc;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._CitadelStation.SubGrid.Arc;

[UsedImplicitly]
public sealed class ArcStopConsoleBoundUserInterface : BoundUserInterface
{
    private ArcStopConsoleWindow? _window;

    public ArcStopConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<ArcStopConsoleWindow>();
        _window.OnSend += stop => SendMessage(new ArcSendHoverMessage(stop));
        _window.OnSchedule += (schedule, run) => SendMessage(new ArcSetScheduleMessage(schedule, run));
        _window.OnBlueprint += (cells, platforms) => SendMessage(new ArcSetHoverBlueprintMessage(cells, platforms));
        _window.OnBuild += (cells, platforms) => SendMessage(new ArcBuildHoverMessage(cells, platforms));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (_window != null && state is ArcStopConsoleState cast)
            _window.UpdateState(cast);
    }
}
