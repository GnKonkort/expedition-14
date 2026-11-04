using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;

namespace Content.Shared._CitadelStation.SubGrid.Components;

/// <summary>
/// Marks a MapGrid as a vehicle sub-grid: phases through other MapGrid hulls
/// and uses bumper fixtures against walls/objects.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true, fieldDeltas: true)]
public sealed partial class SubGridComponent : Component
{
    public const string BumperFixtureId = "subgrid_bumper";

    /// <summary>Prefix for per-tile hard deck fixtures (legacy; perimeter rails preferred).</summary>
    public const string DeckFixturePrefix = "subgrid_deck_";

    /// <summary>Prototype for per-tile Kinematic boarding barrier entities.</summary>
    public const string PerimeterPrototypeId = "SubGridPerimeterBlocker";

    /// <summary>Maximum tile count (including empty checks on expand).</summary>
    [DataField, AutoNetworkedField]
    public int MaxTiles = 128;

    /// <summary>Whether the antigrav core currently allows Dynamic movement.</summary>
    [DataField, AutoNetworkedField]
    public bool DriveEnabled;

    [DataField, AutoNetworkedField]
    public SubGridMovementMode Mode = SubGridMovementMode.Fighter;

    /// <summary>Cars / tanks: flight selected on the core (see <see cref="SubGridAntigravComponent.Flying"/>).</summary>
    [DataField, AutoNetworkedField]
    public bool Flying;

    /// <summary>
    /// Handling profile actually in use right now. Equals <see cref="Mode"/>, except a flying car / tank in
    /// open space handles like a hover tank. Server-maintained.
    /// </summary>
    [ViewVariables]
    public SubGridMovementMode EffectiveMode = SubGridMovementMode.Fighter;

    /// <summary>
    /// Car / tank on the ground (host grid + gravity): driven like a vehicle instead of a shuttle.
    /// Server-maintained each tick.
    /// </summary>
    [ViewVariables]
    public bool Grounded;

    /// <summary>Pilot input captured from the console last tick (ground driving). -1..1, forward / right positive.</summary>
    [ViewVariables]
    public float DriveThrottle;

    [ViewVariables]
    public float DriveSteer;

    [ViewVariables]
    public float DriveBrake;

    /// <summary>Tick the drive input was captured on; input older than a tick counts as released.</summary>
    [ViewVariables]
    public Robust.Shared.Timing.GameTick DriveInputTick;

    /// <summary>Ground driving: where the turning pivot should be after the last step (host-local).</summary>
    [ViewVariables]
    public System.Numerics.Vector2 GroundPivotExpected;

    /// <summary>Ground driving: commanded pivot velocity (host-local). Model state, not re-measured each step.</summary>
    [ViewVariables]
    public System.Numerics.Vector2 GroundPivotVelocity;

    /// <summary>False after a real push (wall / vehicle): next step re-measures from the ride velocity.</summary>
    [ViewVariables]
    public bool GroundPivotValid;

    /// <summary>Car: current front-wheel steering angle (rad, positive = right). Turns at a finite rate.</summary>
    [ViewVariables]
    public float SteerAngle;

    /// <summary>
    /// Authoritative boarding/exit tiles (stairs/docks). Checked via SubGrid world transform,
    /// not stair entity pose — survives host motion and temporary stair reparents.
    /// </summary>
    [DataField, AutoNetworkedField]
    public HashSet<Vector2i> BoardingTiles = new();

    /// <summary>
    /// Added to half-tile when building per-floor hull fixtures / wall resolve boxes.
    /// Negative = inset so the pad can sit flush against walls without an early physics gap.
    /// </summary>
    [DataField]
    public float BumperEnlarge = -0.02f;

    /// <summary>MapGrid currently under this SubGrid (station / shuttle).</summary>
    [DataField, AutoNetworkedField]
    public EntityUid? HostGrid;

    /// <summary>SubGrid origin in host-local space while attached.</summary>
    [DataField, AutoNetworkedField]
    public Vector2 HostLocalPosition;

    [DataField, AutoNetworkedField]
    public Angle HostLocalRotation;

    [DataField, AutoNetworkedField]
    public bool HostPoseValid;

    /// <summary>Velocity relative to host, in host-local space. Thrusters change this while driving.</summary>
    [DataField, AutoNetworkedField]
    public Vector2 RelativeLinearVelocity;

    [DataField, AutoNetworkedField]
    public float RelativeAngularVelocity;

    /// <summary>
    /// Legacy flag from soft host-weld experiment. Always false now — soft welds jerked at high host speed.
    /// Hard kinematic snap is used instead.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool HostWelded;

    /// <summary>Legacy weld joint id; cleared on attach.</summary>
    [ViewVariables]
    public string? HostWeldJointId;

    /// <summary>Previous host world sample for delta follow while driving (server / prediction local).</summary>
    [ViewVariables]
    public Vector2 LastHostWorldPosition;

    [ViewVariables]
    public Angle LastHostWorldRotation;

    [ViewVariables]
    public Vector2 LastHostLinearVelocity;

    [ViewVariables]
    public float LastHostAngularVelocity;

    [ViewVariables]
    public bool HostMotionSampleValid;
}
