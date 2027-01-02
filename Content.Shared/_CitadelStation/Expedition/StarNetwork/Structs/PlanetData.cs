using Content.Shared.Weapons.Melee.Components;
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

    public PlanetData(float orbitRadius, float orbitalSpeed, float size, float initialAngle, string biomePrototypeId)
    {
        this.OrbitalSpeed = orbitalSpeed;
        this.OrbitRadius = orbitRadius;
        this.Size = size;
        this.InitialAngle = initialAngle;
        this.BiomePrototypeId = biomePrototypeId;
    }
}
