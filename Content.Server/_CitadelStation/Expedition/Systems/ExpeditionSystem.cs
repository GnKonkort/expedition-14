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

namespace Content.Server._CitadelStation.Expedition.Systems;

public sealed class ExpeditionSystem : SharedExpeditionSystem {
    [Dependency] private readonly SharedUserInterfaceSystem _uiSystem = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedContainerSystem _containerSystem = default!;
    [Dependency] private readonly GameTicker _gameTick = default!;

    [Dependency] private readonly ChatSystem _chat = default!;
    List<ExpeditionGoalCompletion> goals = new List<ExpeditionGoalCompletion>();
    private readonly ISawmill _saw = Logger.GetSawmill("ExpeditionSystem");
    public override void Initialize() {
        SubscribeLocalEvent<ExpeditionConsoleComponent, BoundUIOpenedEvent>(OnConsoleInterfaceOpened);
        SubscribeLocalEvent<ExpeditionConsoleComponent, EntInsertedIntoContainerMessage>(OnItemInserted);
    }

    private void OnItemInserted(Entity<ExpeditionConsoleComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (ent.Comp.CashSlot.ContainerSlot is not BaseContainer cashslot){
            _saw.Error($"Failed to turn into BaseContainer!");
            return;
        }

        if (!TryComp<StackComponent>(args.Entity, out var stack)) {
            _saw.Error("Failed to get StackComponent!");
            return;
        }

        var cashAmount = stack.Count;

        var query = EntityQueryEnumerator<ExpeditionRuleComponent, GameRuleComponent, AccumulateMoneyGoalComponent>();

        while (query.MoveNext(out var uid, out var _exp, out var _gamerule, out var _accGoal)) {
            _accGoal.AccumulatedAmount += cashAmount;
            _chat.TrySendInGameICMessage(ent.Owner, $"Successfully deposited {cashAmount} spesos to expedition account. Goal is complete for {(float)_accGoal.AccumulatedAmount}/ {(float)_accGoal.RequiredAmount}%", InGameICChatType.Speak, ChatTransmitRange.Normal);
            _containerSystem.CleanContainer(cashslot);
        }
    }

    private void OnConsoleInterfaceOpened(Entity<ExpeditionConsoleComponent> ent, ref BoundUIOpenedEvent args)
    {
        var query = EntityQueryEnumerator<ExpeditionRuleComponent, ActiveGameRuleComponent>();
        var completionPrc = 0.0f;
    }
}
