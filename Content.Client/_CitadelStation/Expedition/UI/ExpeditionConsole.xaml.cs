using Content.Client.UserInterface.Controls;
using Content.Shared._CitadelStation.Expedition.Records;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.XAML;

namespace Content.Client._CitadelStation.Expedition.UI;

public sealed partial class ExpeditionConsole : FancyWindow
{
    private readonly BoxContainer _goalListContainer;
    private readonly ScrollContainer _goalScroll;
    private readonly Label _noGoalsLabel;
    private readonly Label _expeditionHeader;
    public ExpeditionConsole()
    {
        RobustXamlLoader.Load(this);

        _goalListContainer = FindControl<BoxContainer>("GoalListContainer");
        _goalScroll        = FindControl<ScrollContainer>("GoalScroll");
        _noGoalsLabel      = FindControl<Label>("NoGoalsLabel");
        _expeditionHeader  = FindControl<Label>("HeaderLabel");

        SetGoals(Loc.GetString("expedition-name-missing"),null);
    }
    public void SetGoals(string expeditionName, List<ExpeditionGoalCompletion>? goals)
    {
        _goalListContainer.DisposeAllChildren();
        var any = false;
        if (goals is not null) {
            foreach (var goal in goals)
            {
                any = true;
                _goalListContainer.AddChild(new ExpeditionConsoleGoalEntry(goal.Goal, goal.Description, goal.Icon, goal.Completion));
            }
        }

        _expeditionHeader.Text = expeditionName;

        _noGoalsLabel.Visible = !any;
        _goalScroll.Visible = any;
    }
}
