using Content.Shared._CitadelStation.Expedition.StarNetwork.Structs;
using Robust.Shared.Serialization;

namespace Content.Shared._CitadelStation.Expedition.StarNetwork.UI;

[Serializable, NetSerializable]
public sealed partial class SolarSystemViewBoundUserInterfaceState : BoundUserInterfaceState {
    public string SolarSystemName;
    public string SolarSystemDescription;
    public List<PlanetData>? planets;
    public SolarSystemViewBoundUserInterfaceState(string _solarSystemName, string _solarSystemDescription, List<PlanetData>? _planets)
    {
        SolarSystemName = _solarSystemName;
        SolarSystemDescription = _solarSystemDescription;
        planets = _planets;
    }
}
