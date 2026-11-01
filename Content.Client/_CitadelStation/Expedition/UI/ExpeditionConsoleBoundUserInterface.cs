using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Content.Shared._CitadelStation.Expedition.ExpeditionConsole;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._CitadelStation.Expedition.UI;

public sealed partial class ExpeditionConsoleBoundUserinterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{

    private ExpeditionConsole _window = default!;
    protected override void Open()
    {
        base.Open();

        if (_window == null)
        {
            _window = this.CreateWindow<ExpeditionConsole>();
        }
    }

    protected override void UpdateState(BoundUserInterfaceState message)
    {
        if (message is not ExpeditionConsoleBoundUserInterfaceState expeditionMessage)
            return;

        var expeditionName = Loc.GetString("expedition-name-missing");

        if (expeditionMessage.ExpeditionName is not null) {
            expeditionName = expeditionMessage.ExpeditionName;
        }

        _window.SetGoals(expeditionName, expeditionMessage.Goals);
    }
}
