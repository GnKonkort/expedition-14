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
    public ExpeditionConsole()
    {
        RobustXamlLoader.Load(this);

        _goalListContainer = FindControl<BoxContainer>("GoalListContainer");
        _goalScroll        = FindControl<ScrollContainer>("GoalScroll");
        _noGoalsLabel      = FindControl<Label>("NoGoalsLabel");

        SetGoals();
    }
    public void SetGoals()
    {
        _goalListContainer.DisposeAllChildren();
        var any = false;

        /*foreach (var goal in goals)
        {
            var entry = new ExpeditionGoalEntry();
            entry.SetData(goal);
            entry.OnSubmitPressed += () => SubmitGoal(goal);
            GoalListContainer.AddChild(entry);
            any = true;
        }*/

        _noGoalsLabel.Visible = !any;
        _goalScroll.Visible = any;
    }

    /*private void SubmitGoal(ExpeditionGoalData goal)
    {
        // Send BUI message / network event here.
    }*/
}
