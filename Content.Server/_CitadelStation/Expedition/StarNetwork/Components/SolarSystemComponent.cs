using Robust.Shared.GameObjects;

namespace Content.Server._CitadelStation.Expedition.StarNetwork.Components;


public sealed partial class SolarSystemComponent : Component
{
    [DataField(required: true)]
    public string SolarSystemName = default!;

    [DataField(required: true)]
    public string SolarSystemDescription = "[UNKNOWN]";

    [DataField(required: true)]
    public int CelestialBodiesCount = 0;

    [DataField(required: true)]
    public int DangerBudget = 100;

    [DataField(required: true)]
    public int GoodnessBudget = 100;
}
