using Robust.Shared.GameStates;

namespace Content.Shared._CitadelStation.SubGrid.Components;

/// <summary>
/// Car wheel mounted on a SubGrid edge tile; its sprite hangs off the outer side of the tile.
/// Each wheel adds ground drive while the car is on another grid. Front wheels turn with the steering.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class SubGridWheelComponent : Component
{
    /// <summary>Visual steering angle of this wheel (rad, around its own centre). Zero for rear wheels.</summary>
    [DataField, AutoNetworkedField]
    public float Steer;
}

public enum SubGridWheelLayers : byte
{
    Wheel,
}
