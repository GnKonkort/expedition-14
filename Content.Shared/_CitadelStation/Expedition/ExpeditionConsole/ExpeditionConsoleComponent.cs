using Content.Shared._CitadelStation.Expedition.Systems;
using Content.Shared.Containers.ItemSlots;

namespace Content.Shared._CitadelStation.Expedition.Components;

[RegisterComponent, Access(typeof(SharedExpeditionSystem))]
public sealed partial class ExpeditionConsoleComponent : Component {

    public string CashSlotId = "expeditionCashSlot";
    public ItemSlot CashSlot = new();
}
