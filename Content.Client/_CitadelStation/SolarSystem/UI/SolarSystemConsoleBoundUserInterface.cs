using Content.Shared._CitadelStation.Expedition.StarNetwork.UI;
using Robust.Client.UserInterface;

namespace Content.Client._CitadelStation.SolarSystem.UI;
public sealed class SolarSystemConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private SolarSystemMenu? solarSystemMenu;
    protected override void Open()
    {
        base.Open();
        IoCManager.InjectDependencies(this);
        if (solarSystemMenu != null) return;

        solarSystemMenu = this.CreateWindow<SolarSystemMenu>();
    }

    public override void Update()
    {

    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        Logger.Debug($"Recieved new state!");
        if (state is not SolarSystemViewBoundUserInterfaceState solar || solarSystemMenu == null) return;
        if (solar.planets != null) {
            Logger.Debug($"Recieved new state!");
            solarSystemMenu.SetPlanets(solar.planets);
        }
    }
}
