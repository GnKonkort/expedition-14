using Robust.Client.UserInterface;

namespace Content.Client._CitadelStation.SolarSystem.UI;
public sealed class SolarSystemConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private SolarSystemMenu? solarSystemMenu;
    protected override void Open()
    {
        base.Open();

        if (solarSystemMenu != null) return;

        solarSystemMenu = this.CreateWindow<SolarSystemMenu>();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
    }
}
