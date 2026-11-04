using Content.Shared._CitadelStation.SubGrid;
using Robust.Shared.Prototypes;

namespace Content.Shared._CitadelStation.SubGrid.Components;

/// <summary>
/// Station machine that opens a fabricator UI to design and extrude a SubGrid vehicle pad.
/// </summary>
[RegisterComponent]
public sealed partial class SubGridPadComponent : Component
{
    [DataField]
    public string SteelSlotId = "steel_slot";

    [DataField]
    public string UraniumSlotId = "uranium_slot";

    /// <summary>Test recipe: 5 steel sheets.</summary>
    [DataField]
    public int SteelSheetsRequired = 5;

    /// <summary>Test recipe: 5 uranium sheets.</summary>
    [DataField]
    public int UraniumSheetsRequired = 5;

    [DataField]
    public string SteelStackType = "Steel";

    [DataField]
    public string UraniumStackType = "Uranium";

    /// <summary>How many tiles in front of the pad to place the blueprint AABB center.</summary>
    [DataField]
    public float SpawnOffsetTiles = 2.5f;

    [DataField]
    public EntProtoId AntigravPrototype = "SubGridAntigrav";

    [DataField]
    public EntProtoId ConsolePrototype = "SubGridConsole";

    [DataField]
    public EntProtoId StairsPrototype = "SubGridStairs";

    [DataField]
    public EntProtoId ThrusterPrototype = "SubGridThruster";

    [DataField]
    public EntProtoId GyroscopePrototype = "SubGridGyroscope";

    [DataField]
    public string FloorTileId = "Plating";

    /// <summary>
    /// Current design on this machine. Kept server-side so it survives closing the window and is shared
    /// by everyone using the fabricator.
    /// </summary>
    [ViewVariables]
    public SubGridFabricatorCell[] Blueprint = new SubGridFabricatorCell[SubGridFabricatorConstants.CellCount];

    /// <summary>Vehicle type selected for the current design.</summary>
    [ViewVariables]
    public SubGridVehicleType BlueprintType = SubGridVehicleType.Car;

    [DataField]
    public EntProtoId WheelPrototype = "SubGridWheel";

    [DataField]
    public EntProtoId TrackPrototype = "SubGridTrack";

    /// <summary>Minimum dot product between pad facing and vector-to-user (front arc).</summary>
    [DataField]
    public float FrontDotMin = 0.25f;
}
