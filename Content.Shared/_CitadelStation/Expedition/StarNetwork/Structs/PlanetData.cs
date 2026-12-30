using Robust.Shared.Serialization;

namespace Content.Shared._CitadelStation.Expedition.StarNetwork.Structs;

[Serializable, NetSerializable]
public struct PlanetData
{
    public float OrbitRadius;
    public float OrbitalSpeed;
    public float Size;
    public float InitialAngle;
    public string BiomePrototypeId;
}
