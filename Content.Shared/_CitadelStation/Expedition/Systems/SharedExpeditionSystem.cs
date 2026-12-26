using Content.Shared._CitadelStation.Expedition.Components;
using Content.Shared.Containers.ItemSlots;

namespace Content.Shared._CitadelStation.Expedition.Systems;

public partial class SharedExpeditionSystem : EntitySystem {

    [Dependency] private readonly ItemSlotsSystem _itemSlotsSystem = default!;
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ExpeditionConsoleComponent, ComponentInit>(onComponentInit);
        SubscribeLocalEvent<ExpeditionConsoleComponent, ComponentRemove>(onComponentRemove);
    }

    private void onComponentRemove(Entity<ExpeditionConsoleComponent> ent, ref ComponentRemove args)
    {
        
    }

    private void onComponentInit(Entity<ExpeditionConsoleComponent> ent, ref ComponentInit args)
    {
        
    }
}
