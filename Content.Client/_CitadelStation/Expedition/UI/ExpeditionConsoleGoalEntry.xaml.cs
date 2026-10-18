using Content.Client.UserInterface.Controls;
using Content.Shared._CitadelStation.Expedition.Records;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.XAML;

namespace Content.Client._CitadelStation.Expedition.UI;

public sealed partial class ExpeditionConsoleGoalEntry : PanelContainer
{
    public ExpeditionConsoleGoalEntry()
    {
        RobustXamlLoader.Load(this);
    }
}
