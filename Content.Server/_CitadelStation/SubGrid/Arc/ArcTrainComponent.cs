using Robust.Shared.Timing;

namespace Content.Server._CitadelStation.SubGrid.Arc;

/// <summary>
/// Arc hover train state, on the leading platform. The train sits on the path segment <see cref="Back"/> →
/// <see cref="Front"/> at <see cref="Position"/> tiles from Back and always faces Front: it can only move
/// forward (towards Front) or backward. <see cref="Trail"/> lists the stops behind Back, nearest first,
/// so coupled platforms and reversing follow the path actually travelled.
/// </summary>
[RegisterComponent]
public sealed partial class ArcTrainComponent : Component
{
    /// <summary>Platforms, leader first.</summary>
    [ViewVariables]
    public List<EntityUid> Platforms = new();

    [ViewVariables]
    public EntityUid Back;

    [ViewVariables]
    public EntityUid Front;

    [ViewVariables]
    public float Position;

    /// <summary>Signed speed along the segment (+ = towards Front), tiles/s.</summary>
    [ViewVariables]
    public float Speed;

    [ViewVariables]
    public List<EntityUid> Trail = new();

    /// <summary>Distance between platform centres along the path.</summary>
    [ViewVariables]
    public float Spacing = 4f;

    // ── Autopilot ──────────────────────────────────────────────────────
    [ViewVariables]
    public EntityUid? Target;

    /// <summary>Stops still to pass after the segment end we are heading for (autopilot).</summary>
    [ViewVariables]
    public List<EntityUid> Route = new();

    [ViewVariables]
    public bool Dwelling;

    [ViewVariables]
    public TimeSpan DwellUntil;

    [ViewVariables]
    public List<(EntityUid Stop, float Dwell)> Schedule = new();

    [ViewVariables]
    public bool RunSchedule;

    [ViewVariables]
    public int ScheduleIndex;

    // ── Manual (pilot console on a platform) ───────────────────────────
    [ViewVariables]
    public float Throttle;

    [ViewVariables]
    public float Brake;

    [ViewVariables]
    public GameTick InputTick;

    /// <summary>Autopilot stays off until this time after the last manual input.</summary>
    [ViewVariables]
    public TimeSpan ManualUntil;
}
