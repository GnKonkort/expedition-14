using Content.Shared._CitadelStation.Expedition.Components;
using Content.Server._CitadelStation.Expedition.Components;
using Content.Shared.GameTicking.Components;
using Content.Shared._CitadelStation.Expedition.ExpeditionConsole;
using Content.Shared._CitadelStation.Expedition.Records;
using Robust.Shared.Containers;
using Content.Shared.Stacks;
using Content.Server.Popups;
using Content.Server.Chat.Systems;
using Robust.Shared.Timing;
using Content.Server.GameTicking;
using System.Linq;
using Content.Shared.Containers.ItemSlots;
using Content.Shared._CitadelStation.Expedition.Systems;
using Content.Server._CitadelStation.Expedition.Goals.Components;
using Content.Shared._CitadelStation.Expedition.Components;
using Content.Shared._CitadelStation.Expedition.ExpeditionConsole.UI;
using Robust.Server.GameObjects;
using Content.Shared.Interaction;
using Content.Shared.Cargo.Components;
using Content.Server._CitadelStation.Expedition.Goals.Systems;
using Robust.Shared.Audio.Systems;
using Content.Shared.Sound.Components;

namespace Content.Server._CitadelStation.Expedition.Systems;

public sealed class ExpeditionSystem : SharedExpeditionSystem {
    [Dependency] private readonly UserInterfaceSystem  _uiSystem = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedContainerSystem _containerSystem = default!;
    [Dependency] private readonly GameTicker _gameTick = default!;
    [Dependency] private readonly EnsureBluespaceComms _ensureBluespaceComms = default!;
    [Dependency] private readonly AccumulateMoneyGoalSystem _accumulateMoneyGoalSystem = default!;
    [Dependency] private SharedAudioSystem _audio = default!;

    [Dependency] private readonly ChatSystem _chat = default!;
    List<ExpeditionGoalCompletion> goals = new List<ExpeditionGoalCompletion>();
    private readonly ISawmill _saw = Logger.GetSawmill("ExpeditionSystem");
    public override void Initialize() {
        SubscribeLocalEvent<ExpeditionConsoleComponent, BoundUIOpenedEvent>(OnConsoleInterfaceOpened);
        SubscribeLocalEvent<ExpeditionConsoleComponent, InteractUsingEvent>(OnInteractUsing);
    }

    private void OnInteractUsing(Entity<ExpeditionConsoleComponent> ent, ref InteractUsingEvent args) {
        if (HasComp<CashComponent>(args.Used) && TryComp<StackComponent>(args.Used, out var _stack) && _gameTick.IsGameRuleActive<AccumulateMoneyGoalComponent>()) {
            _accumulateMoneyGoalSystem.AdjustMoney(_stack.Count);
            QueueDel(args.Used);
        }
    }


    private void OnConsoleInterfaceOpened(Entity<ExpeditionConsoleComponent> ent, ref BoundUIOpenedEvent args)
    {
        var query = EntityQueryEnumerator<ActiveGameRuleComponent, ExpeditionGoalMetadataComponent>();

        var goals = new List<ExpeditionGoalCompletion>();

        while (query.MoveNext(out var uid, out var gameRuleComponent, out var expeditionGoalMetadataComponent))
        {
            goals.Add(new ExpeditionGoalCompletion(expeditionGoalMetadataComponent.GoalName,
                                                   expeditionGoalMetadataComponent.GoalDescription,
                                                   expeditionGoalMetadataComponent.completion,
                                                   expeditionGoalMetadataComponent.icon));
            _saw.Debug($"Added new goal to the UI client state: {expeditionGoalMetadataComponent.GoalName}, {expeditionGoalMetadataComponent.GoalDescription}, {expeditionGoalMetadataComponent.completion}");
        }

        var gamerule = EntityQueryEnumerator<ActiveGameRuleComponent, ExpeditionRuleComponent, MetaDataComponent>();

        string expeditionName = Loc.GetString("expedition-name-missing");

        while (gamerule.MoveNext(out var uid, out var exp, out var metadata))
        {
            expeditionName = metadata.EntityName;
        }

        var state = new ExpeditionConsoleBoundUserInterfaceState(expeditionName, goals);
        _saw.Debug($"Sending state: {state.Goals}");
        _uiSystem.SetUiState(args.Entity, ExpeditionConsoleUIKey.Key, state);
    }
}
