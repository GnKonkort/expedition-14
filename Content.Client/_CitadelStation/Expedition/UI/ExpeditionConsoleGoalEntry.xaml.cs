using Content.Client.UserInterface.Controls;
using Content.Shared._CitadelStation.Expedition.Records;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.XAML;

namespace Content.Client._CitadelStation.Expedition.UI;

public sealed partial class ExpeditionConsoleGoalEntry : PanelContainer
{
    private readonly Label GoalLabel;
    private readonly Label GoalDescirption;

    public ExpeditionConsoleGoalEntry(string label, string description)
    {
        RobustXamlLoader.Load(this);
        GoalLabel = FindControl<Label>("GoalLabel");
        GoalDescirption = FindControl<Label>("GoalDescription");

        GoalLabel.Text = label;
        GoalDescirption.Text = description;
    }
}
