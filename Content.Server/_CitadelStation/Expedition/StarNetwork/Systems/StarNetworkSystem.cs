using Content.Shared._CitadelStation.Expedition.StarNetwork.Components;
using Content.Shared._CitadelStation.Expedition.StarNetwork.Structs;
using Content.Shared._CitadelStation.Expedition.StarNetwork.Systems;
using Content.Shared._CitadelStation.Expedition.StarNetwork.UI;
using Robust.Server.GameObjects;

namespace Content.Server._CitadelStation.Expedition.StarNetwork.Systems;

public sealed partial class StarNetworkSystem : StarNetworkSharedSystem
{
    [Dependency] private UserInterfaceSystem _ui = default!;
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SolarSystemConsoleComponent, BoundUIOpenedEvent>(SolarConsoleOpened);
    }

    private void SolarConsoleOpened(Entity<SolarSystemConsoleComponent> ent, ref BoundUIOpenedEvent args)
    {
        var state = new SolarSystemViewBoundUserInterfaceState("Example System", "Example Description", new List<PlanetData> { new PlanetData(1.0f, 0.1f, 0.1f, 0.0f, "Lush")});
        _ui.SetUiState(ent.Owner, SolarSystemViewKey.Key, state);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
    }
}
