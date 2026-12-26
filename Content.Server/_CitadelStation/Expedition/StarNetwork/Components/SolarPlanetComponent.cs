using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Robust.Shared.GameObjects;

namespace Content.Server._CitadelStation.Expedition.StarNetwork.Components;

public sealed partial class SolarPlanetComponent : Robust.Shared.GameObjects.Component
{
    [DataField(required: true)]
    public string PlanetName = "[UNKNOWN]";

    [DataField(required: true)]
    public string PlanetDescription = "[UNKNOWN]";

    [DataField(required: true)]
    public string BiomeTemplatePrototypeId = "Continental";
}
