using Content.Client.UserInterface.Controls;
using Content.Shared._CitadelStation.Expedition.Records;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.XAML;
using Robust.Shared.Utility;

namespace Content.Client._CitadelStation.Expedition.UI;

public sealed partial class ExpeditionConsoleGoalEntry : PanelContainer
{
    private readonly Label GoalLabel;
    private readonly Label GoalDescirption;
    private readonly TextureRect GoalIcon;
    private readonly ProgressBar GoalProgressBar;

    [Dependency] private readonly IEntityManager _entityManager = default!;

    private readonly SpriteSystem _spriteSystem;

    public ExpeditionConsoleGoalEntry(string label, string description, SpriteSpecifier icon, float progressValue)
    {

        RobustXamlLoader.Load(this);
        IoCManager.InjectDependencies(this);

        GoalLabel = FindControl<Label>("GoalLabel");
        GoalDescirption = FindControl<Label>("GoalDescription");
        GoalIcon = FindControl<TextureRect>("GoalSprite");
        GoalProgressBar = FindControl<ProgressBar>("GoalProgressBar");

        _spriteSystem = _entityManager.System<SpriteSystem>();

        GoalLabel.Text = label;
        GoalDescirption.Text = description;
        GoalIcon.Texture = _spriteSystem.Frame0(icon);
        GoalProgressBar.Value = progressValue;
    }
}
