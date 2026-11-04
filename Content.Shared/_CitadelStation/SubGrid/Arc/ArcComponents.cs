using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._CitadelStation.SubGrid.Arc;

/// <summary>
/// Arc hover stop. Stops are linked with a multitool (ArcLink ports); each link is a straight path segment
/// that arc hovers ride. Linked stops on different grids are held together by a rope.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ArcStopComponent : Component
{
    /// <summary>Stops this one is linked to (undirected). Server-maintained from device links.</summary>
    [AutoNetworkedField]
    public HashSet<EntityUid> Links = new();
}

/// <summary>Marks a SubGrid platform belonging to an arc hover train (leader holds <c>ArcTrainComponent</c>).</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ArcHoverComponent : Component
{
    [AutoNetworkedField]
    public EntityUid Leader;

    /// <summary>0 = leading platform, 1.. = coupled platforms behind it.</summary>
    [AutoNetworkedField]
    public int Index;
}

/// <summary>Stop console: shows the network, calls / sends the hover, edits its schedule, builds a hover.</summary>
[RegisterComponent]
public sealed partial class ArcStopConsoleComponent : Component
{
    /// <summary>Unlinked consoles use the nearest stop within this range.</summary>
    [DataField]
    public float AutoStopRange = 3f;

    [ViewVariables]
    public SubGridFabricatorCell[] Blueprint = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.ArcHover);

    [ViewVariables]
    public int Platforms = 1;
}

[Serializable, NetSerializable]
public enum ArcStopConsoleUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class ArcStopInfo
{
    public NetEntity Stop;
    public string Name;

    public ArcStopInfo(NetEntity stop, string name)
    {
        Stop = stop;
        Name = name;
    }
}

[Serializable, NetSerializable]
public sealed class ArcScheduleEntry
{
    public NetEntity Stop;
    public float Dwell;

    public ArcScheduleEntry(NetEntity stop, float dwell)
    {
        Stop = stop;
        Dwell = dwell;
    }
}

[Serializable, NetSerializable]
public sealed class ArcStopConsoleState : BoundUserInterfaceState
{
    /// <summary>Stop this console belongs to (null: none in range).</summary>
    public NetEntity? HomeStop;
    public List<ArcStopInfo> Stops;
    /// <summary>Hovers (trains) in the network: 0 or 1.</summary>
    public int Hovers;
    public int HoverPlatforms;
    public string HoverStatus;
    public List<ArcScheduleEntry> Schedule;
    public bool RunSchedule;
    public SubGridFabricatorCell[] Blueprint;
    public int Platforms;

    public ArcStopConsoleState(
        NetEntity? homeStop,
        List<ArcStopInfo> stops,
        int hovers,
        int hoverPlatforms,
        string hoverStatus,
        List<ArcScheduleEntry> schedule,
        bool runSchedule,
        SubGridFabricatorCell[] blueprint,
        int platforms)
    {
        HomeStop = homeStop;
        Stops = stops;
        Hovers = hovers;
        HoverPlatforms = hoverPlatforms;
        HoverStatus = hoverStatus;
        Schedule = schedule;
        RunSchedule = runSchedule;
        Blueprint = blueprint;
        Platforms = platforms;
    }
}

/// <summary>Send the network's hover to <see cref="Stop"/> (the console's own stop = "call here").</summary>
[Serializable, NetSerializable]
public sealed class ArcSendHoverMessage(NetEntity stop) : BoundUserInterfaceMessage
{
    public readonly NetEntity Stop = stop;
}

[Serializable, NetSerializable]
public sealed class ArcSetScheduleMessage(List<ArcScheduleEntry> schedule, bool run) : BoundUserInterfaceMessage
{
    public readonly List<ArcScheduleEntry> Schedule = schedule;
    public readonly bool Run = run;
}

[Serializable, NetSerializable]
public sealed class ArcSetHoverBlueprintMessage(SubGridFabricatorCell[] cells, int platforms) : BoundUserInterfaceMessage
{
    public readonly SubGridFabricatorCell[] Cells = cells;
    public readonly int Platforms = platforms;
}

[Serializable, NetSerializable]
public sealed class ArcBuildHoverMessage(SubGridFabricatorCell[] cells, int platforms) : BoundUserInterfaceMessage
{
    public readonly SubGridFabricatorCell[] Cells = cells;
    public readonly int Platforms = platforms;
}
