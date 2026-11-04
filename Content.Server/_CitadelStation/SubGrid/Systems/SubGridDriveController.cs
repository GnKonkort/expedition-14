using System.Numerics;
using Content.Server.Physics.Controllers;
using Content.Server.Shuttles.Components;
using Content.Shared.Gravity;
using Content.Shared._CitadelStation.SubGrid;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Controllers;
using Robust.Shared.Physics.Systems;

namespace Content.Server._CitadelStation.SubGrid.Systems;

/// <summary>
/// Per-vehicle-type propulsion and handling.
/// <para><b>Shuttle-style</b> (fighters, hover tanks, and cars / tanks without ground contact): writes the pad's
/// <see cref="ShuttleComponent.LinearThrust"/> / <see cref="ShuttleComponent.AngularThrust"/> /
/// <see cref="ShuttleComponent.BaseMaxLinearVelocity"/> before <see cref="MoverController"/> runs, so normal
/// console piloting moves it.</para>
/// <list type="bullet">
/// <item><b>Fighter</b>: thrusters. Fast in open space; over another grid thrust and top speed drop and it
/// bleeds speed. Top speed falls with size (÷√tiles past <see cref="FighterFullSpeedTiles"/>).</item>
/// <item><b>Hover</b>: thrusters, twice the thrust and top speed it used to have.</item>
/// <item><b>Car / Tank without gravity</b>: no traction. Flight on + open space: thrusters with today's
/// hover handling. Yaw only from gyroscopes.</item>
/// </list>
/// <para><b>Ground driving</b> (car / tank on a host grid with gravity): MoverController hands us the pilot
/// input (<see cref="TryCaptureGroundInput"/>) instead of applying forces, and we drive the host-relative
/// velocity directly:</para>
/// <list type="bullet">
/// <item><b>Tank</b>: throttle along the hull, tracks kill side-slip, turns on the spot.</item>
/// <item><b>Car</b>: throttle along the hull, front wheels steer at a finite rate, yaw = speed · tan(steer) /
/// wheelbase — it cannot turn standing still and turns the other way in reverse. Tyres grip but slide a little.</item>
/// </list>
/// </summary>
public sealed class SubGridDriveController : VirtualController
{
    [Dependency] private readonly SubGridMovementSystem _movement = default!;
    [Dependency] private readonly SubGridHostFollowSystem _hostFollow = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly Robust.Shared.Timing.IGameTiming _timing = default!;

    /// <summary>Stock shuttle top speed; today's hover-tank / flight baseline.</summary>
    public const float BaseMaxSpeed = 23.07f;

    public const float FighterSpaceMaxSpeed = 30f;
    /// <summary>Fighters up to this many tiles get full top speed; above it speed falls as √(this / tiles).</summary>
    public const float FighterFullSpeedTiles = 12f;
    public const float FighterGridThrustMul = 0.3f;
    public const float FighterGridSpeedMul = 0.35f;
    /// <summary>Fraction of excess host-relative speed a fighter loses per second over a grid.</summary>
    public const float FighterGridDrag = 0.6f;

    public const float HoverMul = 2f;

    // ── Car ────────────────────────────────────────────────────────────
    public const float CarAccel = 5f;
    public const float CarMaxSpeed = 9f;
    public const float CarReverseFraction = 0.4f;
    public const float CarCoastDecel = 1.5f;
    public const float CarBrakeDecel = 12f;
    /// <summary>Max front-wheel angle (rad, ~34°).</summary>
    public const float CarMaxSteer = 0.6f;
    /// <summary>How fast the wheels turn towards the input (rad/s), and back to centre when released.</summary>
    public const float CarSteerRate = 1.8f;
    public const float CarSteerReturnRate = 2.6f;
    /// <summary>Side-slip decay per second (higher = more grip).</summary>
    public const float CarGrip = 9f;
    public const float CarMinWheelbase = 1.5f;
    /// <summary>One wheel per this many tiles gives full car performance.</summary>
    public const float TilesPerWheel = 4f;

    // ── Tank ───────────────────────────────────────────────────────────
    public const float TankAccel = 2.5f;
    public const float TankMaxSpeed = 5f;
    public const float TankReverseFraction = 0.6f;
    public const float TankCoastDecel = 4f;
    public const float TankBrakeDecel = 10f;
    /// <summary>Turn rate on the spot (rad/s); a bit slower while moving.</summary>
    public const float TankTurnRate = 1.3f;
    public const float TankTurnAccel = 5f;
    public const float TankGrip = 16f;

    /// <summary>Pivot drift below this (tiles) is corrected; anything bigger was a real push (wall, vehicle).</summary>
    private const float PivotCorrectionMaxError = 0.25f;

    /// <summary>Never write exactly zero thrust: MoverController divides by it.</summary>
    private const float MinThrust = 0.001f;

    private readonly Dictionary<EntityUid, List<EntityUid>> _wheels = new();
    private readonly float[] _linear = new float[4];

    public override void Initialize()
    {
        // Must run before the shuttle mover reads the thrust, and before host follow consumes relative velocity.
        UpdatesBefore.Add(typeof(MoverController));
        UpdatesBefore.Add(typeof(SubGridHostFollowSystem));
        base.Initialize();
    }

    /// <summary>Flying cars / tanks handle like a hover tank, but only in open space.</summary>
    public static SubGridMovementMode GetEffectiveMode(SubGridComponent sub) =>
        sub.Flying && SubGridVehicleTypes.CanFly(sub.Mode) && sub.HostGrid == null
            ? SubGridMovementMode.Hover
            : sub.Mode;

    /// <summary>Ground vehicle touching a grid with gravity: wheels / tracks have traction.</summary>
    public bool IsGrounded(EntityUid uid, SubGridComponent sub)
    {
        return SubGridVehicleTypes.CanFly(sub.Mode) &&
               sub.HostGrid != null &&
               TryComp(uid, out GravityComponent? gravity) &&
               gravity.Enabled;
    }

    /// <summary>
    /// Called by MoverController with the collated pilot input. For a grounded car / tank we keep the input for
    /// the ground model and tell the mover to skip its shuttle forces.
    /// </summary>
    public bool TryCaptureGroundInput(EntityUid uid, Vector2 linearInput, float angularInput, float brakeInput)
    {
        if (!TryComp(uid, out SubGridComponent? sub) || !sub.DriveEnabled || !sub.Grounded)
            return false;

        sub.DriveThrottle = Math.Clamp(linearInput.Y, -1f, 1f);
        // Strafe right (D) and rotate right (E) both steer right.
        sub.DriveSteer = Math.Clamp(linearInput.X + angularInput, -1f, 1f);
        sub.DriveBrake = Math.Clamp(brakeInput, 0f, 1f);
        sub.DriveInputTick = _timing.CurTick;
        return true;
    }

    public override void UpdateBeforeSolve(bool prediction, float frameTime)
    {
        base.UpdateBeforeSolve(prediction, frameTime);

        _wheels.Clear();
        var wheels = EntityQueryEnumerator<SubGridWheelComponent, TransformComponent>();
        while (wheels.MoveNext(out var wheelUid, out _, out var wheelXform))
        {
            if (wheelXform.GridUid is not { } grid)
                continue;

            if (!_wheels.TryGetValue(grid, out var list))
            {
                list = new List<EntityUid>();
                _wheels[grid] = list;
            }

            list.Add(wheelUid);
        }

        var query = EntityQueryEnumerator<SubGridComponent, ShuttleComponent, PhysicsComponent, MapGridComponent>();
        while (query.MoveNext(out var uid, out var sub, out var shuttle, out var body, out var grid))
        {
            var effective = GetEffectiveMode(sub);
            if (effective != sub.EffectiveMode)
            {
                sub.EffectiveMode = effective;
                _movement.ApplyMode(uid, effective, sub.DriveEnabled);
            }

            sub.Grounded = IsGrounded(uid, sub);

            if (!sub.DriveEnabled)
            {
                sub.SteerAngle = 0f;
                sub.GroundPivotValid = false;
                UpdateWheelVisuals(uid, sub);
                continue;
            }

            // Ground vehicles always yaw (wheels / tracks on the ground, gyros elsewhere).
            if (SubGridVehicleTypes.CanFly(sub.Mode) && body.FixedRotation)
                _physics.SetFixedRotation(uid, false, body: body);

            var profile = ComputeProfile(uid, sub, shuttle, body, grid, effective);
            for (var i = 0; i < 4; i++)
            {
                var thrust = MathF.Max(profile.Linear[i], MinThrust);
                shuttle.LinearThrust[i] = thrust;
                // Equal base/current keeps MoverController's tier scaling neutral: cap = BaseMaxLinearVelocity.
                shuttle.BaseLinearThrust[i] = thrust;
            }

            shuttle.AngularThrust = MathF.Max(profile.Angular, 0f);
            shuttle.BaseMaxLinearVelocity = profile.MaxSpeed;

            if (sub.Grounded)
            {
                DriveOnGround(uid, sub, body, grid, profile.MaxSpeed, frameTime);
            }
            else
            {
                sub.SteerAngle = 0f;
                sub.GroundPivotValid = false;

                // Fighters over a grid gradually lose speed above their (low) grid cap.
                if (sub.Mode == SubGridMovementMode.Fighter && sub.HostGrid != null)
                {
                    var rel = sub.RelativeLinearVelocity;
                    if (rel.Length() > profile.MaxSpeed)
                        sub.RelativeLinearVelocity = rel * MathF.Max(0f, 1f - FighterGridDrag * frameTime);
                }
            }

            UpdateWheelVisuals(uid, sub);
        }
    }

    #region Ground driving

    private void DriveOnGround(
        EntityUid uid,
        SubGridComponent sub,
        PhysicsComponent body,
        MapGridComponent grid,
        float maxSpeed,
        float dt)
    {
        if (dt <= 0f)
            return;

        // Everything in the host's frame: heading = pad rotation relative to the host.
        var heading = sub.HostLocalRotation;
        var forward = heading.RotateVec(new Vector2(0f, 1f));
        var right = heading.RotateVec(new Vector2(1f, 0f));

        // The pad's pose (HostLocal*) is its grid origin — the SW corner. Turning "around the origin"
        // swung the hull in an arc. Work with the velocity of a proper pivot instead:
        // tank = hull centre (turns on the spot), car = middle of the rear axle.
        var pivot = heading.RotateVec(PivotLocal(uid, sub, grid));
        // Pivot velocity is model state; re-measuring it from the ride velocity fed our own drift correction
        // back in as "motion" and the pivot crept. Only re-measure after a real push.
        var rel = sub.GroundPivotValid
            ? sub.GroundPivotVelocity
            : sub.RelativeLinearVelocity - SwingVelocity(sub.RelativeAngularVelocity, pivot, dt);

        // Close the loop on the pivot: host follow damps / adjusts relative velocity a little every step,
        // which made a pivot turn creep. Pull small errors back; accept big ones (walls, other vehicles).
        var pivotNow = sub.HostLocalPosition + pivot;
        var correction = Vector2.Zero;
        if (sub.GroundPivotValid)
        {
            var error = pivotNow - sub.GroundPivotExpected;
            if (error.Length() < PivotCorrectionMaxError)
                correction = -error / dt;
        }
        var vF = Vector2.Dot(rel, forward);
        var vR = Vector2.Dot(rel, right);
        float omega;

        // Physics runs several substeps per tick: input captured last tick stays valid for all of them.
        // Older input means nobody is at the console -> coast, wheels re-centre.
        var fresh = _timing.CurTick.Value - sub.DriveInputTick.Value <= 1;
        var throttle = fresh ? sub.DriveThrottle : 0f;
        var steer = fresh ? sub.DriveSteer : 0f;
        var brake = fresh ? sub.DriveBrake : 0f;

        if (sub.Mode == SubGridMovementMode.Tracks)
        {
            vF = Longitudinal(vF, throttle, brake, maxSpeed, maxSpeed * TankReverseFraction,
                TankAccel, TankCoastDecel, TankBrakeDecel, dt);
            vR *= MathF.Exp(-TankGrip * dt);

            // Pivot turn: right input = clockwise (negative angular velocity).
            var moving = MathF.Abs(vF) > 0.5f;
            var target = -steer * TankTurnRate * (moving ? 0.8f : 1f);
            omega = MoveToward(sub.RelativeAngularVelocity, target, TankTurnAccel * dt);
        }
        else
        {
            var factor = WheelFactor(_wheels.GetValueOrDefault(uid)?.Count ?? 0, CountTiles(uid, grid));
            vF = Longitudinal(vF, throttle, brake, maxSpeed, maxSpeed * CarReverseFraction,
                CarAccel * factor, CarCoastDecel, CarBrakeDecel, dt);
            vR *= MathF.Exp(-CarGrip * dt);

            // Wheels take time to turn — that lag is what makes it feel like steering, not rotating.
            var targetSteer = steer * CarMaxSteer;
            var rate = MathF.Abs(steer) > 0.01f ? CarSteerRate : CarSteerReturnRate;
            sub.SteerAngle = MoveToward(sub.SteerAngle, targetSteer, rate * dt);

            // Bicycle model: no turning while stopped; reversing turns the other way automatically.
            var wheelbase = Wheelbase(uid, grid);
            omega = -vF * MathF.Tan(sub.SteerAngle) / wheelbase;
        }

        // Back to the origin's velocity: pivot motion + the origin swinging around the pivot.
        var pivotVelocity = forward * vF + right * vR;
        sub.RelativeLinearVelocity = pivotVelocity + correction + SwingVelocity(omega, pivot, dt);
        sub.GroundPivotExpected = pivotNow + pivotVelocity * dt;
        sub.GroundPivotVelocity = pivotVelocity;
        sub.GroundPivotValid = true;
        sub.RelativeAngularVelocity = omega;
        _hostFollow.DirtyRidePose(uid, sub);
        _hostFollow.ApplyRideVelocity(uid, sub, body);
    }

    /// <summary>
    /// Velocity of the grid origin (offset <c>-pivot</c> from the pivot) from turning at ω for one step.
    /// Host follow integrates position with a straight step; using the exact chord of the arc (instead of
    /// ω × r, its tangent) keeps the pivot fixed instead of drifting outward every substep.
    /// </summary>
    private static Vector2 SwingVelocity(float omega, Vector2 pivot, float dt)
    {
        if (dt <= 0f)
            return new Vector2(omega * pivot.Y, -omega * pivot.X); // -ω × pivot

        var rotated = new Angle(omega * dt).RotateVec(pivot);
        return (pivot - rotated) / dt;
    }

    /// <summary>
    /// Pad-local point the vehicle turns about: hull centre for tanks, rear-axle centre for cars
    /// (falls back to the hull centre without wheels).
    /// </summary>
    public Vector2 PivotLocal(EntityUid uid, SubGridComponent sub, MapGridComponent grid)
    {
        var centre = grid.LocalAABB.Center;
        if (sub.Mode != SubGridMovementMode.Car || !_wheels.TryGetValue(uid, out var list) || list.Count == 0)
            return centre;

        var rear = float.MaxValue;
        foreach (var wheel in list)
        {
            rear = MathF.Min(rear, Transform(wheel).LocalPosition.Y);
        }

        return new Vector2(centre.X, rear);
    }

    /// <summary>Forward speed after one tick of throttle / brake / rolling resistance.</summary>
    public static float Longitudinal(
        float v,
        float throttle,
        float brake,
        float maxForward,
        float maxReverse,
        float accel,
        float coastDecel,
        float brakeDecel,
        float dt)
    {
        if (brake > 0.01f)
            return MoveToward(v, 0f, brakeDecel * brake * dt);

        if (MathF.Abs(throttle) < 0.01f || accel <= 0f)
            return MoveToward(v, 0f, coastDecel * dt);

        var target = throttle > 0f ? throttle * maxForward : throttle * maxReverse;
        // Pressing against the current direction of travel brakes first.
        var opposing = v * target < 0f;
        return MoveToward(v, target, (opposing ? MathF.Max(accel, brakeDecel * 0.6f) : accel) * dt);
    }

    public static float MoveToward(float current, float target, float maxDelta)
    {
        if (MathF.Abs(target - current) <= maxDelta)
            return target;

        return current + MathF.Sign(target - current) * maxDelta;
    }

    /// <summary>Distance between front-most and rear-most wheel along the hull (pad-local Y).</summary>
    private float Wheelbase(EntityUid uid, MapGridComponent grid)
    {
        if (!_wheels.TryGetValue(uid, out var list) || list.Count < 2)
            return MathF.Max(CarMinWheelbase, grid.LocalAABB.Height * 0.7f);

        var min = float.MaxValue;
        var max = float.MinValue;
        foreach (var wheel in list)
        {
            var y = Transform(wheel).LocalPosition.Y;
            min = MathF.Min(min, y);
            max = MathF.Max(max, y);
        }

        return MathF.Max(CarMinWheelbase, max - min);
    }

    /// <summary>Front wheels (front half of the wheelbase) show the steering angle.</summary>
    private void UpdateWheelVisuals(EntityUid uid, SubGridComponent sub)
    {
        if (!_wheels.TryGetValue(uid, out var list) || list.Count == 0)
            return;

        var min = float.MaxValue;
        var max = float.MinValue;
        foreach (var wheel in list)
        {
            var y = Transform(wheel).LocalPosition.Y;
            min = MathF.Min(min, y);
            max = MathF.Max(max, y);
        }

        var mid = (min + max) / 2f;
        foreach (var wheel in list)
        {
            if (!TryComp(wheel, out SubGridWheelComponent? comp))
                continue;

            var front = max - min > 0.1f && Transform(wheel).LocalPosition.Y > mid;
            // Sprite space is relative to the wheel's own (side-facing) rotation; right steer = clockwise.
            var want = front ? -sub.SteerAngle : 0f;
            if (MathF.Abs(comp.Steer - want) < 0.02f)
                continue;

            comp.Steer = want;
            Dirty(wheel, comp);
        }
    }

    #endregion

    public readonly record struct DriveProfile(float[] Linear, float Angular, float MaxSpeed);

    /// <summary>Thrust per direction (N), yaw torque and top speed for this vehicle right now.</summary>
    public DriveProfile ComputeProfile(
        EntityUid uid,
        SubGridComponent sub,
        ShuttleComponent shuttle,
        PhysicsComponent body,
        MapGridComponent grid,
        SubGridMovementMode effective)
    {
        var onGrid = sub.HostGrid != null;
        var angular = SumThrust(shuttle.AngularThrusters);
        for (var i = 0; i < 4; i++)
        {
            _linear[i] = SumThrust(shuttle.LinearThrusters[i]);
        }

        switch (sub.Mode)
        {
            case SubGridMovementMode.Fighter:
            {
                var size = MathF.Min(1f, MathF.Sqrt(FighterFullSpeedTiles / MathF.Max(1, CountTiles(uid, grid))));
                var max = FighterSpaceMaxSpeed * size;
                if (onGrid)
                {
                    Scale(_linear, FighterGridThrustMul);
                    max *= FighterGridSpeedMul;
                }

                return new DriveProfile(_linear, angular, max);
            }

            case SubGridMovementMode.Hover:
                Scale(_linear, HoverMul);
                return new DriveProfile(_linear, angular, BaseMaxSpeed * HoverMul);

            case SubGridMovementMode.Car:
            case SubGridMovementMode.Tracks:
            {
                // Ground driving ignores thrust; only the top speed matters.
                if (sub.Grounded)
                {
                    Scale(_linear, 0f);
                    var max = sub.Mode == SubGridMovementMode.Car
                        ? CarMaxSpeed * MathF.Max(WheelFactor(_wheels.GetValueOrDefault(uid)?.Count ?? 0, CountTiles(uid, grid)), 0.01f)
                        : TankMaxSpeed;
                    return new DriveProfile(_linear, 0f, max);
                }

                // No traction. Flying in open space: thrusters with today's hover handling.
                // Otherwise drift. Yaw only from gyroscopes either way.
                if (effective != SubGridMovementMode.Hover)
                    Scale(_linear, 0f);

                return new DriveProfile(_linear, angular, BaseMaxSpeed);
            }

            default:
                return new DriveProfile(_linear, angular, BaseMaxSpeed);
        }
    }

    /// <summary>0..1: full performance at one wheel per <see cref="TilesPerWheel"/> tiles (never less than 4 wheels).</summary>
    public static float WheelFactor(int wheels, int tiles)
    {
        if (wheels <= 0)
            return 0f;

        var needed = MathF.Max(SubGridFabricatorConstants.MinWheels, tiles / TilesPerWheel);
        return MathF.Min(1f, wheels / needed);
    }

    private float SumThrust(List<EntityUid> thrusters)
    {
        var sum = 0f;
        foreach (var thruster in thrusters)
        {
            if (TryComp(thruster, out ThrusterComponent? comp) && comp.IsOn)
                sum += comp.Thrust;
        }

        return sum;
    }

    private static void Scale(float[] values, float by)
    {
        for (var i = 0; i < values.Length; i++)
        {
            values[i] *= by;
        }
    }

    private int CountTiles(EntityUid uid, MapGridComponent grid)
    {
        var count = 0;
        var tiles = _map.GetAllTilesEnumerator(uid, grid);
        while (tiles.MoveNext(out var tile))
        {
            if (tile is { } t && !t.Tile.IsEmpty)
                count++;
        }

        return count;
    }
}
