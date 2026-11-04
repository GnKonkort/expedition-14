namespace Content.Shared._CitadelStation.SubGrid;

/// <summary>
/// Drive profile selected on a sub-grid antigrav core.
/// </summary>
public enum SubGridMovementMode : byte
{
    Fighter = 0,
    Tracks = 1,
    Car = 2,
    Hover = 3,
    ArcHover = 4,
}

public static class SubGridVehicleTypes
{
    /// <summary>Handling profile a freshly built vehicle of this type uses.</summary>
    public static SubGridMovementMode ModeFor(SubGridVehicleType type) => type switch
    {
        SubGridVehicleType.Fighter => SubGridMovementMode.Fighter,
        SubGridVehicleType.Car => SubGridMovementMode.Car,
        SubGridVehicleType.Tank => SubGridMovementMode.Tracks,
        SubGridVehicleType.ArcHover => SubGridMovementMode.ArcHover,
        _ => SubGridMovementMode.Hover,
    };

    /// <summary>Ground vehicles that can switch between driving and (open-space) flight.</summary>
    public static bool CanFly(SubGridMovementMode mode) =>
        mode is SubGridMovementMode.Car or SubGridMovementMode.Tracks;
}
