using System.Numerics;
using Content.Client._Arcane.ERP.Clothing;
using Content.Client._Arcane.ERP.OrgansAppearance.SoftDeform;
using Content.Shared._Arcane.ERP.Clothing;
using Content.Shared._Arcane.ERP.OrgansAppearance;
using Content.Shared._Arcane.ERP.Preferences;
using Content.Shared.Armor;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Tag;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Utility;
using Robust.Shared.ContentPack;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._Arcane.ERP.OrgansAppearance;

/// <summary>
/// Breast bounce spring. The breast overlay sways as a layer, with a softer
/// mesh deform on top. Front view splits the pair into two independent masses.
/// Other species still move the layer as a whole.
/// Armor/hardsuits suppress by default. Worn items can also carry
/// <see cref="ErpBreastBounceModifierComponent"/> or the tags
/// ErpBreastBounceDisable / ErpBreastBounceDampen.
/// Soft-chest principle: Body Soft Physics by SANGUO / Sideria
/// (https://github.com/sanguodxj-byte/Bodyphysics). See docs/soft-body-deform/ATTRIBUTION.md.
/// Signature check commit for the jiggle-physics branch.
/// Commit identity uses Guardsman23 and 237577596+Guardsman23@users.noreply.github.com.
/// </summary>
public sealed class ErpBreastBounceSystem : EntitySystem
{
    private const string BreastLayerKey = "erp_breasts";
    private const string BreastLeftLayerKey = "erp_breasts_L";
    private const string BreastRightLayerKey = "erp_breasts_R";
    private const string JumpsuitLeftLayerKey = "erp_jumpsuit_breasts_L";
    private const string JumpsuitRightLayerKey = "erp_jumpsuit_breasts_R";
    private const string OuterClothingSlot = "outerClothing";
    private const float DampenTagMultiplier = 0.4f;

    private static readonly ProtoId<TagPrototype> HardsuitTag = "Hardsuit";
    private static readonly ProtoId<TagPrototype> BounceDisableTag = "ErpBreastBounceDisable";
    private static readonly ProtoId<TagPrototype> BounceDampenTag = "ErpBreastBounceDampen";

    private const float DisplayScaleY = 0.034f;
    private const float DisplayScaleX = 0.028f;
    private const float MaxDisplayY = 0.055f;
    private const float MaxDisplayX = 0.028f;
    private const float Pixel = 1f / 32f;

    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly TagSystem _tag = default!;
    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly ErpJumpsuitBreastStretchSystem _jumpsuitStretch = default!;

    private readonly Dictionary<EntityUid, EntityBounceState> _states = new();
    private readonly List<string> _layerKeyScratch = new();
    private readonly List<EntityUid> _staleScratch = new();
    private BreastSoftAssets? _softAssets;

    public override void Initialize()
    {
        base.Initialize();
        _softAssets = new BreastSoftAssets(_resources);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        foreach (var state in _states.Values)
            DisposeMesh(state);

        _states.Clear();
        _softAssets?.Dispose();
        _softAssets = null;
    }

    public override void FrameUpdate(float frameTime)
    {
        if (frameTime <= 0f)
            return;

        var dt = Math.Clamp(frameTime, 0.001f, 0.05f);
        var query = EntityQueryEnumerator<ErpOrganVisualsComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var visuals, out var sprite, out var xform))
        {
            if (!visuals.Organs.TryGetValue(ErpOrganSlots.Breasts, out var breastCfg))
            {
                ClearEntity(uid, sprite);
                continue;
            }

            var bounce = BreastBouncePreferences.Normalize(visuals.BreastBounce);
            var wornMultiplier = GetWornBounceMultiplier(uid);
            if (!bounce.Enabled || wornMultiplier <= 0.001f)
            {
                ClearEntity(uid, sprite);
                continue;
            }

            bounce = bounce.Clone();
            bounce.Bounce *= wornMultiplier;
            bounce.SideBounce *= wornMultiplier;

            if (!TryResolveBounceLayerKeys(uid, sprite, visuals, bounce, _layerKeyScratch, out var jumpsuitMode))
            {
                ClearEntity(uid, sprite);
                continue;
            }

            var state = GetState(uid);
            state.JumpsuitMode = jumpsuitMode;
            if (jumpsuitMode)
                _jumpsuitStretch.StripFemaleDisplacement(uid);
            SyncActiveLayers(uid, sprite, state, _layerKeyScratch);

            var vel = TryComp<PhysicsComponent>(uid, out var physics)
                ? physics.LinearVelocity
                : Vector2.Zero;

            var worldRot = _xform.GetWorldRotation(xform);
            var yawDelta = (float) (worldRot - new Angle(state.LastYaw)).Reduced().Theta;
            state.LastYaw = (float) worldRot.Theta;

            // Pose space: +X is sprite right, +Y is sprite down. Floor is screen-down,
            // expressed in that space so lying and camera rotation still pull the mass down.
            var draw = (worldRot + _eye.CurrentEye.Rotation + sprite.Rotation).Reduced();
            var floorLocal = (-draw).RotateVec(new Vector2(0f, -1f));
            var floorPose = new Vector2(floorLocal.X, -floorLocal.Y);
            if (floorPose.LengthSquared() > 0.0001f)
                floorPose = Vector2.Normalize(floorPose);
            else
                floorPose = new Vector2(0f, 1f);

            var lieAmount = Math.Clamp(
                MathF.Abs((float) sprite.Rotation.Reduced().Theta) / (MathF.PI * 0.5f),
                0f,
                1f);

            // Prediction snaps make raw frame deltas jitter. Follow velocity, then
            // take acceleration from that smoothed curve.
            if (!state.HasMotionSample || (vel - state.SmoothedVelocity).LengthSquared() > 49f)
            {
                state.SmoothedVelocity = vel;
                state.LastSmoothedVelocity = vel;
                state.HasMotionSample = true;
            }
            else
            {
                var follow = 1f - MathF.Exp(-16f * dt);
                state.LastSmoothedVelocity = state.SmoothedVelocity;
                state.SmoothedVelocity = Vector2.Lerp(state.SmoothedVelocity, vel, follow);
            }

            if (state.SmoothedVelocity.LengthSquared() < 0.0016f)
                state.SmoothedVelocity = Vector2.Zero;

            var accelWorld = (state.SmoothedVelocity - state.LastSmoothedVelocity) / dt;
            var accelLocal = (-draw).RotateVec(accelWorld);
            var accel = new Vector2(accelLocal.X, -accelLocal.Y);
            var velLocal = (-draw).RotateVec(state.SmoothedVelocity);
            var velPose = new Vector2(velLocal.X, -velLocal.Y);
            state.LastVelocity = state.SmoothedVelocity;

            var size = Math.Clamp(breastCfg.Size, 1, 4);
            var sizeNorm = size / 4f;
            // Stored caps stay at the old defaults. Strength maps those caps to
            // the current approved motion, and leaves 1% and 5% visibly apart.
            var bounceAmt = BreastBouncePreferences.Strength(bounce.Bounce, BreastBouncePreferences.MaxBounce);
            var sideAmt = BreastBouncePreferences.Strength(bounce.SideBounce, BreastBouncePreferences.MaxSideBounce);

            var intensity = sizeNorm * 1.18f * bounceAmt;
            // Overlay must not permanently sag away from the suit hole.
            var weight = jumpsuitMode ? 0f : sizeNorm * 0.7f * 0.4075f * bounceAmt;
            var floppiness = Math.Clamp(0.18f + 0.2625f * bounceAmt, 0.15f, 0.85f);

            var walkSpeed = Math.Clamp(state.SmoothedVelocity.Length(), 0f, 6.5f);
            // Keep the stride near the spring's resonance so walk and sprint stay
            // on the same motion, with sprint simply driving it harder.
            state.WalkPhase += dt * (8.6f + walkSpeed * 1.05f);
            if (state.WalkPhase > MathF.PI * 64f)
                state.WalkPhase -= MathF.PI * 64f;

            var breastDir = CurrentBreastDirection(xform);
            var sideView = breastDir is RsiDirection.East or RsiDirection.West;
            var yawRate = Math.Clamp(yawDelta / dt, -18f, 18f);
            var sag = jumpsuitMode
                ? lieAmount * 0.28f * 0.90f * bounceAmt
                : weight + lieAmount * 0.34f * 0.85f * bounceAmt;

            TickOne(
                state,
                accel,
                velPose,
                walkSpeed,
                yawRate,
                intensity,
                floorPose * sag,
                floppiness,
                sideAmt,
                lieAmount,
                bounce.Synchronized,
                dt);

            TickTips(state, bounce.Synchronized, dt);
            TickSouthSway(state, breastDir, walkSpeed, sideAmt, dt);

            foreach (var key in _layerKeyScratch)
            {
                if (!_sprite.LayerMapTryGet((uid, sprite), key, out var layerIdx, false))
                    continue;

                ApplyBounceLayer(
                    uid,
                    sprite,
                    layerIdx,
                    state,
                    breastCfg.Size,
                    bounce,
                    sideAmt,
                    jumpsuitMode,
                    sideView,
                    breastDir,
                    floorPose,
                    lieAmount,
                    sag);
            }
        }

        _staleScratch.Clear();
        foreach (var uid in _states.Keys)
        {
            if (!HasComp<ErpOrganVisualsComponent>(uid))
                _staleScratch.Add(uid);
        }

        foreach (var uid in _staleScratch)
        {
            if (!_states.Remove(uid, out var stale))
                continue;

            if (TryComp<SpriteComponent>(uid, out var sprite))
                RestoreLayers(uid, sprite, stale);

            DisposeMesh(stale);
        }
    }

    private float GetWornBounceMultiplier(EntityUid uid)
    {
        var multiplier = 1f;

        if (_inventory.TryGetSlotEntity(uid, OuterClothingSlot, out var outer) &&
            (HasComp<ArmorComponent>(outer.Value) || _tag.HasTag(outer.Value, HardsuitTag)))
        {
            multiplier = 0f;
        }

        var enumerator = _inventory.GetSlotEnumerator(uid);
        while (enumerator.NextItem(out var item))
        {
            if (TryComp<ErpBreastBounceModifierComponent>(item, out var modifier))
                multiplier = MathF.Min(multiplier, Math.Clamp(modifier.Multiplier, 0f, 1f));

            if (_tag.HasTag(item, BounceDisableTag))
                multiplier = 0f;
            else if (_tag.HasTag(item, BounceDampenTag))
                multiplier = MathF.Min(multiplier, DampenTagMultiplier);
        }

        return multiplier;
    }

    private bool TryResolveBounceLayerKeys(
        EntityUid uid,
        SpriteComponent sprite,
        ErpOrganVisualsComponent visuals,
        BreastBouncePreferences bounce,
        List<string> keysOut,
        out bool jumpsuitMode)
    {
        keysOut.Clear();
        jumpsuitMode = false;

        var breastsCovered = visuals.CoveredSlots.Contains(ErpOrganSlots.Breasts);
        if (!breastsCovered)
        {
            if (!_sprite.LayerMapTryGet((uid, sprite), BreastLayerKey, out var breastIdx, false))
                return false;

            // Front split hides the combined layer. Bounce stays on while either
            // half is still mapped.
            var splitAlive =
                _sprite.LayerMapTryGet((uid, sprite), BreastLeftLayerKey, out _, false) ||
                _sprite.LayerMapTryGet((uid, sprite), BreastRightLayerKey, out _, false);
            if (!sprite[breastIdx].Visible && !splitAlive)
                return false;

            keysOut.Add(BreastLayerKey);
            return true;
        }

        if (!TryComp<ErpJumpsuitStretchComponent>(uid, out var stretch) ||
            string.IsNullOrEmpty(stretch.BounceLayerKeyActive))
            return false;

        var key = stretch.BounceLayerKeyActive;
        if (!_sprite.LayerMapTryGet((uid, sprite), key, out var idx, false))
            return false;

        var clothSplitAlive =
            _sprite.LayerMapTryGet((uid, sprite), JumpsuitLeftLayerKey, out _, false) ||
            _sprite.LayerMapTryGet((uid, sprite), JumpsuitRightLayerKey, out _, false);
        if (!sprite[idx].Visible && !clothSplitAlive)
            return false;

        keysOut.Add(key);
        jumpsuitMode = true;
        return true;
    }

    private void SyncActiveLayers(EntityUid uid, SpriteComponent sprite, EntityBounceState state, List<string> active)
    {
        for (var i = state.ActiveLayerKeys.Count - 1; i >= 0; i--)
        {
            var oldKey = state.ActiveLayerKeys[i];
            if (active.Contains(oldKey))
                continue;

            if (_sprite.LayerMapTryGet((uid, sprite), oldKey, out var oldIdx, false))
            {
                RestoreMeshLayer(uid, sprite, oldIdx, state);
                ResetLayer(uid, sprite, oldIdx);
                _sprite.LayerSetVisible((uid, sprite), oldIdx, true);
            }

            HideSplitLayers(uid, sprite, state.JumpsuitMode);

            state.ActiveLayerKeys.RemoveAt(i);
        }

        foreach (var key in active)
        {
            if (!state.ActiveLayerKeys.Contains(key))
                state.ActiveLayerKeys.Add(key);
        }
    }

    private static void TickOne(
        EntityBounceState state,
        Vector2 accel,
        Vector2 velPose,
        float walkSpeed,
        float yawRate,
        float bounceIntensity,
        Vector2 rest,
        float floppiness,
        float sideAmt,
        float lieAmount,
        bool synchronized,
        float dt)
    {
        // Each breast is its own mass. A shared spring kept both cups on one line.
        // Nude and cloth use the same drive so front-view travel matches.
        var fade = Math.Clamp(walkSpeed / 0.45f, 0f, 1f);
        var speedNorm = walkSpeed < 0.08f ? 0f : MathF.Min(1.85f, MathF.Pow(walkSpeed / 2.5f, 0.85f));
        var gaitAxis = lieAmount > 0.35f
            ? Vector2.Normalize(rest.LengthSquared() > 0.0001f ? rest : new Vector2(0f, 1f))
            : new Vector2(0f, 1f);

        // Sideways travel follows the side-bounce strength. At the ceiling this
        // matches the previous default drive.
        var lateral = Math.Clamp(velPose.X, -6.5f, 6.5f);
        var sideDrive = 0.32f * sideAmt;

        var omega = 14.4f - floppiness * 3.6f;
        var zeta = 0.78f - floppiness * 0.10f;
        // The other side runs a little slower, and a touch slower still when the
        // profile asks for separate motion. The pair then never lands on one beat.
        var phaseGap = synchronized ? 0.42f : 0.85f;
        var rightOmegaScale = synchronized ? 0.94f : 0.86f;

        StepMass(
            state.Sim,
            state.WalkPhase,
            gaitAxis,
            accel,
            lateral,
            walkSpeed,
            yawRate,
            bounceIntensity,
            rest,
            omega,
            zeta,
            sideDrive,
            fade,
            speedNorm,
            1f,
            dt);
        StepMass(
            state.Right,
            state.WalkPhase + phaseGap,
            gaitAxis,
            accel,
            lateral,
            walkSpeed,
            yawRate,
            bounceIntensity,
            rest,
            omega * rightOmegaScale,
            zeta * 0.96f,
            sideDrive,
            fade,
            speedNorm,
            -1f,
            dt);
    }

    private static void StepMass(
        BreastPhysicsSim sim,
        float phase,
        Vector2 gaitAxis,
        Vector2 accel,
        float lateral,
        float walkSpeed,
        float yawRate,
        float bounceIntensity,
        Vector2 rest,
        float omega,
        float zeta,
        float sideDrive,
        float fade,
        float speedNorm,
        float sideSign,
        float dt)
    {
        // Two periods that do not divide evenly keep the stride from repeating
        // as a perfect metronome. The free end still follows the body.
        var wave = MathF.Sin(phase) + 0.22f * MathF.Sin(phase * 2f - 0.55f);
        var uneven = MathF.Sin(phase * 0.5f + sideSign * 0.9f);
        var gait = gaitAxis * (wave * 118f * bounceIntensity * speedNorm * fade);
        // Lateral gait stays small and slow. A full step-locked swing reads as a
        // metronome, and the two breasts already offset each other.
        gait.X += (MathF.Sin(phase * 0.5f + sideSign) * 7f + uneven * 3.5f) * bounceIntensity * speedNorm * fade * sideDrive * sideSign;
        // Strafing still drags the mass, with the peak eased so a side step does
        // not slam the overlay to the travel limit.
        gait.X += -lateral * 92f * bounceIntensity * sideDrive;

        var inertia = -new Vector2(
            Math.Clamp(accel.X, -28f, 28f),
            Math.Clamp(accel.Y, -28f, 28f)) * bounceIntensity * 0.28f;

        var turn = -yawRate * (0.55f + bounceIntensity * 1.35f) * (0.55f + sideDrive) * sideSign;

        var driveY = CompressDrive(gait.Y + inertia.Y);
        var driveX = CompressDrive(gait.X + inertia.X + turn);
        var driveRot = yawRate * bounceIntensity * 0.7f * sideSign;

        var stiffness = omega * omega;
        var damping = 2f * zeta * omega;
        var omegaX = omega * 0.68f;
        var stiffnessX = omegaX * omegaX;
        var dampingX = 2f * (zeta * 1.12f) * omegaX;

        var steps = Math.Clamp((int) MathF.Ceiling(dt / (1f / 80f)), 1, 5);
        var sdt = dt / steps;
        for (var i = 0; i < steps; i++)
        {
            sim.VelY += (driveY + (rest.Y - sim.BounceY) * stiffness - sim.VelY * damping) * sdt;
            sim.BounceY += sim.VelY * sdt;
            sim.VelX += (driveX + (rest.X - sim.BounceX) * stiffnessX - sim.VelX * dampingX) * sdt;
            sim.BounceX += sim.VelX * sdt;
            sim.VelRot += (driveRot + (0f - sim.BounceRot) * 86f - sim.VelRot * 16.5f) * sdt;
            sim.BounceRot += sim.VelRot * sdt;

            SoftLimit(ref sim.BounceY, ref sim.VelY, -0.85f, 1.35f);
            SoftLimit(ref sim.BounceX, ref sim.VelX, -0.62f, 0.62f);
            SoftLimit(ref sim.BounceRot, ref sim.VelRot, -16f, 16f);
        }

        sim.PosY = sim.BounceY;
        sim.PosX = sim.BounceX;
        sim.Rot = sim.BounceRot;
    }

    private static float CompressDrive(float drive)
        => drive / (1f + MathF.Abs(drive) / 150f);

    private static void TickTips(EntityBounceState state, bool synchronized, float dt)
    {
        var steps = Math.Clamp((int) MathF.Ceiling(dt / (1f / 80f)), 1, 5);
        var sdt = dt / steps;
        // The tip hangs off its own root and arrives a couple of frames later.
        // The right tip follows the right root, not the left tip.
        const float tipStiffness = 210f;
        const float tipDamping = 20f;
        var rightStiffness = synchronized ? 198f : 176f;
        var rightDamping = synchronized ? 19f : 17.5f;

        for (var i = 0; i < steps; i++)
        {
            StepTip(ref state.TipLagY, ref state.TipVelY, state.Sim.PosY, tipStiffness, tipDamping, sdt);
            StepTip(ref state.TipLagX, ref state.TipVelX, state.Sim.PosX, 190f, 19f, sdt);
            StepTip(ref state.RightTipLagY, ref state.RightTipVelY, state.Right.PosY, rightStiffness, rightDamping, sdt);
            StepTip(ref state.RightTipLagX, ref state.RightTipVelX, state.Right.PosX, rightStiffness, rightDamping, sdt);
        }
    }

    private static void TickSouthSway(EntityBounceState state, RsiDirection dir, float walkSpeed, float sideAmt, float dt)
    {
        // Whole-breast south sway lags the stride and returns through a slow spring,
        // so the overlay eases west and east instead of tracking a fixed sine.
        var fade = dir == RsiDirection.South
            ? Math.Clamp((walkSpeed - 0.06f) / 0.62f, 0f, 1f) * sideAmt
            : 0f;
        var phase = state.WalkPhase;
        // Half and quarter steps stay continuous across the phase wrap, and they
        // do not reverse on every footfall.
        var slow = MathF.Sin(phase * 0.5f + 0.7f);
        var slower = MathF.Sin(phase * 0.25f + 1.9f);
        var step = MathF.Sin(phase + 0.35f);
        var wave = slow * 0.58f + slower * 0.30f + step * 0.12f;
        var uneven = 0.74f + 0.26f * (0.5f + 0.5f * MathF.Sin(phase * 0.25f + 0.4f));
        var target = wave * uneven * Pixel * 0.38f * fade;

        const float omega = 4.8f;
        const float zeta = 0.94f;
        var stiffness = omega * omega;
        var damping = 2f * zeta * omega;
        var steps = Math.Clamp((int) MathF.Ceiling(dt / (1f / 80f)), 1, 5);
        var sdt = dt / steps;
        for (var i = 0; i < steps; i++)
        {
            state.SouthSwayVel += ((target - state.SouthSway) * stiffness - state.SouthSwayVel * damping) * sdt;
            state.SouthSway += state.SouthSwayVel * sdt;
        }
    }

    private static void StepTip(ref float value, ref float velocity, float target, float stiffness, float damping, float dt)
    {
        velocity += ((target - value) * stiffness - velocity * damping) * dt;
        value += velocity * dt;
    }

    private static void SoftLimit(ref float value, ref float velocity, float min, float max)
    {
        var yPad = MathF.Max(0.12f, (max - min) * 0.14f);

        if (value > max - yPad && velocity > 0f)
        {
            var t = Math.Clamp((value - (max - yPad)) / yPad, 0f, 1f);
            velocity *= 1f - t * 0.82f;
        }
        else if (value < min + yPad && velocity < 0f)
        {
            var t = Math.Clamp((min + yPad - value) / yPad, 0f, 1f);
            velocity *= 1f - t * 0.82f;
        }

        if (value < min)
        {
            value = min;
            if (velocity < 0f)
                velocity = 0f;
        }
        else if (value > max)
        {
            value = max;
            if (velocity > 0f)
                velocity = 0f;
        }
    }

    private void ApplyBounceLayer(
        EntityUid uid,
        SpriteComponent sprite,
        int layerIdx,
        EntityBounceState state,
        int size,
        BreastBouncePreferences bounce,
        float sideAmt,
        bool jumpsuitMode,
        bool sideView,
        RsiDirection dir,
        Vector2 floorPose,
        float lieAmount,
        float sag)
    {
        var meshApplied = TryApplyHumanMesh(
            uid,
            sprite,
            layerIdx,
            state,
            size,
            bounce,
            sideAmt,
            jumpsuitMode,
            dir,
            floorPose,
            lieAmount,
            sag);

        if (!meshApplied && state.MeshActive)
            RestoreMeshLayer(uid, sprite, layerIdx, state);

        var rest = floorPose * sag;
        var splitSouth = dir == RsiDirection.South &&
                         (meshApplied || UsesHumanBreastMesh(uid) || jumpsuitMode) &&
                         TryPresentSouthSplit(
                             uid,
                             sprite,
                             layerIdx,
                             state,
                             jumpsuitMode,
                             rest,
                             sideAmt,
                             floorPose,
                             lieAmount);

        if (splitSouth)
            return;

        HideSplitLayers(uid, sprite, jumpsuitMode);
        _sprite.LayerSetVisible((uid, sprite), layerIdx, true);

        var sim = sideView ? state.Sim : AverageSim(state);
        ApplyVisual(
            uid,
            sprite,
            layerIdx,
            sim,
            rest,
            sideView,
            sideAmt,
            jumpsuitMode,
            dir,
            floorPose,
            lieAmount,
            dir == RsiDirection.South ? state.SouthSway : 0f);
    }

    private static BreastPhysicsSim AverageSim(EntityBounceState state)
    {
        return new BreastPhysicsSim
        {
            PosX = (state.Sim.PosX + state.Right.PosX) * 0.5f,
            PosY = (state.Sim.PosY + state.Right.PosY) * 0.5f,
            VelY = (state.Sim.VelY + state.Right.VelY) * 0.5f,
            Rot = state.Sim.Rot * 0.65f + (state.Right.PosY - state.Sim.PosY) * 8f,
        };
    }

    private bool TryPresentSouthSplit(
        EntityUid uid,
        SpriteComponent sprite,
        int sourceIdx,
        EntityBounceState state,
        bool jumpsuitMode,
        Vector2 rest,
        float sideAmt,
        Vector2 floorPose,
        float lieAmount)
    {
        if (!TryBuildSouthHalves(uid, sprite, sourceIdx, state, jumpsuitMode))
            return false;

        var leftKey = jumpsuitMode ? JumpsuitLeftLayerKey : BreastLeftLayerKey;
        var rightKey = jumpsuitMode ? JumpsuitRightLayerKey : BreastRightLayerKey;
        if (!EnsureSplitLayer(uid, sprite, sourceIdx, leftKey, state.SplitLeftTexture) ||
            !EnsureSplitLayer(uid, sprite, sourceIdx, rightKey, state.SplitRightTexture))
        {
            return false;
        }

        _sprite.LayerSetVisible((uid, sprite), sourceIdx, false);
        state.SplitActive = true;

        if (!_sprite.LayerMapTryGet((uid, sprite), leftKey, out var leftIdx, false) ||
            !_sprite.LayerMapTryGet((uid, sprite), rightKey, out var rightIdx, false))
        {
            return false;
        }

        // Same stride offset on both halves so the whole breast shifts together.
        ApplyVisual(uid, sprite, leftIdx, state.Sim, rest, false, sideAmt, jumpsuitMode, RsiDirection.South, floorPose, lieAmount, state.SouthSway);
        ApplyVisual(uid, sprite, rightIdx, state.Right, rest, false, sideAmt, jumpsuitMode, RsiDirection.South, floorPose, lieAmount, state.SouthSway);
        state.PendingSplitDisposeLeft?.Dispose();
        state.PendingSplitDisposeRight?.Dispose();
        state.PendingSplitDisposeLeft = null;
        state.PendingSplitDisposeRight = null;
        return true;
    }

    private bool TryBuildSouthHalves(
        EntityUid uid,
        SpriteComponent sprite,
        int sourceIdx,
        EntityBounceState state,
        bool jumpsuitMode)
    {
        Image<Rgba32>? owned = null;
        Image<Rgba32> frameSource;
        if (state.MeshActive && state.WarpImage != null)
        {
            frameSource = state.WarpImage;
        }
        else if (TryGetSoftSheet(state, jumpsuitMode, out var sheet) ||
                 TryCaptureAndGetSheet(uid, sprite, sourceIdx, state, jumpsuitMode, out sheet))
        {
            owned = ExtractDirectionFrame(sheet, RsiDirection.South);
            frameSource = owned;
        }
        else
        {
            return false;
        }

        var cleavage = 15f;
        if (state.EnvelopeState != null &&
            BreastSoftEnvelope.TryGet(state.EnvelopeState, RsiDirection.South, out var envelope))
        {
            cleavage = envelope.CleavageX;
        }

        state.SplitLeftImage ??= new Image<Rgba32>(BreastSoftWarp.FrameSize, BreastSoftWarp.FrameSize);
        state.SplitRightImage ??= new Image<Rgba32>(BreastSoftWarp.FrameSize, BreastSoftWarp.FrameSize);
        SplitSouthFrame(frameSource, cleavage, state.SplitLeftImage, state.SplitRightImage);
        owned?.Dispose();

        var splitKey = HashCode.Combine(
            state.LastPoseKey,
            state.MeshActive,
            (int) (cleavage * 10f),
            jumpsuitMode,
            state.SourceState);
        if (state.SplitLeftTexture != null && state.SplitRightTexture != null && state.LastSplitKey == splitKey)
            return true;

        var previousLeft = state.SplitLeftTexture;
        var previousRight = state.SplitRightTexture;
        state.SplitLeftTexture = _clyde.LoadTextureFromImage(state.SplitLeftImage, "erp-breast-split-l");
        state.SplitRightTexture = _clyde.LoadTextureFromImage(state.SplitRightImage, "erp-breast-split-r");
        state.LastSplitKey = splitKey;
        // Layers still point at the previous textures until EnsureSplitLayer swaps them.
        state.PendingSplitDisposeLeft = previousLeft;
        state.PendingSplitDisposeRight = previousRight;
        return true;
    }

    private bool TryCaptureAndGetSheet(
        EntityUid uid,
        SpriteComponent sprite,
        int layerIdx,
        EntityBounceState state,
        bool jumpsuitMode,
        out Image<Rgba32> sheet)
    {
        sheet = null!;
        var size = 2;
        if (TryComp<ErpOrganVisualsComponent>(uid, out var visuals) &&
            visuals.Organs.TryGetValue(ErpOrganSlots.Breasts, out var cfg))
        {
            size = cfg.Size;
        }

        return TryCaptureSoftSource(uid, sprite, layerIdx, state, size, jumpsuitMode) &&
               TryGetSoftSheet(state, jumpsuitMode, out sheet);
    }

    private static Image<Rgba32> ExtractDirectionFrame(Image<Rgba32> sheet, RsiDirection dir)
    {
        var frame = new Image<Rgba32>(BreastSoftWarp.FrameSize, BreastSoftWarp.FrameSize);
        var originX = ((int) dir % 2) * BreastSoftWarp.FrameSize;
        var originY = ((int) dir / 2) * BreastSoftWarp.FrameSize;
        var src = sheet.GetPixelSpan();
        var dest = frame.GetPixelSpan();
        var width = sheet.Width;
        for (var y = 0; y < BreastSoftWarp.FrameSize; y++)
        {
            for (var x = 0; x < BreastSoftWarp.FrameSize; x++)
                dest[y * BreastSoftWarp.FrameSize + x] = src[(originY + y) * width + originX + x];
        }

        return frame;
    }

    private static void SplitSouthFrame(
        Image<Rgba32> frame,
        float cleavageX,
        Image<Rgba32> left,
        Image<Rgba32> right)
    {
        var src = frame.GetPixelSpan();
        var leftSpan = left.GetPixelSpan();
        var rightSpan = right.GetPixelSpan();
        leftSpan.Clear();
        rightSpan.Clear();
        var width = frame.Width;
        // One pixel of overlap keeps the cleavage from opening a gap when the
        // two halves move apart.
        var leftMax = cleavageX + 0.55f;
        var rightMin = cleavageX - 0.55f;

        for (var y = 0; y < BreastSoftWarp.FrameSize; y++)
        {
            for (var x = 0; x < BreastSoftWarp.FrameSize; x++)
            {
                var pixel = src[y * width + x];
                if (pixel.A == 0)
                    continue;

                var cx = x + 0.5f;
                if (cx <= leftMax)
                    leftSpan[y * BreastSoftWarp.FrameSize + x] = pixel;
                if (cx >= rightMin)
                    rightSpan[y * BreastSoftWarp.FrameSize + x] = pixel;
            }
        }
    }

    private bool EnsureSplitLayer(
        EntityUid uid,
        SpriteComponent sprite,
        int sourceIdx,
        string splitKey,
        OwnedTexture? texture)
    {
        if (texture == null)
            return false;

        if (!_sprite.LayerMapTryGet((uid, sprite), splitKey, out var idx, false))
        {
            idx = _sprite.AddTextureLayer((uid, sprite), texture, sourceIdx + 1);
            _sprite.LayerMapSet((uid, sprite), splitKey, idx);
        }

        _sprite.LayerSetTexture((uid, sprite), idx, texture);
        _sprite.LayerSetColor((uid, sprite), idx, sprite[sourceIdx].Color);
        _sprite.LayerSetVisible((uid, sprite), idx, true);
        return true;
    }

    private void HideSplitLayers(EntityUid uid, SpriteComponent sprite, bool jumpsuitMode)
    {
        var leftKey = jumpsuitMode ? JumpsuitLeftLayerKey : BreastLeftLayerKey;
        var rightKey = jumpsuitMode ? JumpsuitRightLayerKey : BreastRightLayerKey;
        HideMappedLayer(uid, sprite, leftKey);
        HideMappedLayer(uid, sprite, rightKey);
        // The other clothing/nude pair must not stay on after a cover change.
        HideMappedLayer(uid, sprite, jumpsuitMode ? BreastLeftLayerKey : JumpsuitLeftLayerKey);
        HideMappedLayer(uid, sprite, jumpsuitMode ? BreastRightLayerKey : JumpsuitRightLayerKey);
    }

    private void HideMappedLayer(EntityUid uid, SpriteComponent sprite, string key)
    {
        if (_sprite.LayerMapTryGet((uid, sprite), key, out var idx, false))
            _sprite.LayerSetVisible((uid, sprite), idx, false);
    }

    private void RemoveSplitLayers(EntityUid uid, SpriteComponent sprite)
    {
        RemoveMappedLayer(uid, sprite, BreastLeftLayerKey);
        RemoveMappedLayer(uid, sprite, BreastRightLayerKey);
        RemoveMappedLayer(uid, sprite, JumpsuitLeftLayerKey);
        RemoveMappedLayer(uid, sprite, JumpsuitRightLayerKey);
    }

    private void RemoveMappedLayer(EntityUid uid, SpriteComponent sprite, string key)
    {
        if (!_sprite.LayerMapTryGet((uid, sprite), key, out var idx, false))
            return;

        _sprite.LayerSetVisible((uid, sprite), idx, false);
        _sprite.LayerMapRemove((uid, sprite), key);
        _sprite.RemoveLayer((uid, sprite), idx);
    }

    private bool TryApplyHumanMesh(
        EntityUid uid,
        SpriteComponent sprite,
        int layerIdx,
        EntityBounceState state,
        int size,
        BreastBouncePreferences bounce,
        float sideAmt,
        bool jumpsuitMode,
        RsiDirection dir,
        Vector2 floorPose,
        float lieAmount,
        float sag)
    {
        if (_softAssets == null)
            return false;

        if (!TryCaptureSoftSource(uid, sprite, layerIdx, state, size, jumpsuitMode))
            return false;

        var pose = BuildSoftPose(state, dir, size, bounce, sideAmt, jumpsuitMode, floorPose, lieAmount, sag);
        // Overlay sway carries the bounce. Mesh deform is a smaller shape change
        // on top of that motion, so the rest cutoff can stay a little higher.
        var restLimit = jumpsuitMode
            ? (state.MeshActive ? 0.03f : 0.06f)
            : (state.MeshActive ? 0.05f : 0.09f);
        if (dir == RsiDirection.North || pose.Magnitude < restLimit)
        {
            if (state.MeshActive)
                RestoreMeshLayer(uid, sprite, layerIdx, state);

            return true;
        }

        if (!TryGetSoftSheet(state, jumpsuitMode, out var sheet))
            return false;

        if (state.EnvelopeState == null ||
            !BreastSoftEnvelope.TryGet(state.EnvelopeState, dir, out var envelope))
        {
            return false;
        }

        // Overlay cloth is already breast-only. A small expand keeps the stretched
        // outline inside the mesh without reaching the arms.
        if (jumpsuitMode)
            envelope = envelope.Expanded(0.6f);

        state.WarpImage ??= new Image<Rgba32>(BreastSoftWarp.FrameSize, BreastSoftWarp.FrameSize);
        BreastSoftWarp.Warp(sheet, dir, envelope, pose, state.WarpImage);

        var poseKey = HashCode.Combine(
            (int) dir,
            state.SourceRsi.ToString(),
            Quantize(pose.LeftTip),
            Quantize(pose.RightTip),
            Quantize(pose.LeftRoot),
            Quantize(pose.RightRoot),
            HashCode.Combine(
                (int) (pose.LeftRollRad * 1000f),
                (int) (pose.RightRollRad * 1000f),
                (int) (pose.LeftSquash * 1000f),
                (int) (pose.RightSquash * 1000f)));

        var layerLostTexture = sprite[layerIdx].RsiState.IsValid || state.WarpTexture == null;
        if (!state.MeshActive || state.LastPoseKey != poseKey || layerLostTexture)
        {
            var uploaded = _clyde.LoadTextureFromImage(state.WarpImage, "erp-breast-soft");
            var previous = state.WarpTexture;
            state.WarpTexture = uploaded;
            state.LastPoseKey = poseKey;
            _sprite.LayerSetTexture((uid, sprite), layerIdx, uploaded);
            previous?.Dispose();
        }

        state.MeshActive = true;
        return true;
    }

    private bool TryCaptureSoftSource(
        EntityUid uid,
        SpriteComponent sprite,
        int layerIdx,
        EntityBounceState state,
        int size,
        bool jumpsuitMode)
    {
        if (!jumpsuitMode && !UsesHumanBreastMesh(uid))
            return false;

        var layer = sprite[layerIdx];
        if (layer.RsiState.IsValid && layer.ActualRsi is { } rsi && layer.RsiState.Name is { } stateName)
        {
            if (jumpsuitMode)
            {
                if (!IsJumpsuitBounceSource(uid, rsi.Path))
                    return false;
            }
            else if (!BreastSoftAssets.IsHumanBreastRsi(rsi.Path))
            {
                return false;
            }

            state.SourceRsi = rsi.Path;
            state.SourceState = jumpsuitMode ? "breast" : stateName;
            state.EnvelopeState = jumpsuitMode ? BreastSoftAssets.SizeState(size) : stateName;
            return true;
        }

        if (!state.MeshActive || state.SourceState == null || state.EnvelopeState == null)
            return false;

        return jumpsuitMode
            ? IsJumpsuitBounceSource(uid, state.SourceRsi)
            : BreastSoftAssets.IsHumanBreastRsi(state.SourceRsi);
    }

    private bool IsJumpsuitBounceSource(EntityUid uid, ResPath path)
    {
        if (BreastSoftAssets.IsJumpsuitOverlayRsi(path))
            return true;

        return TryComp<ErpJumpsuitStretchComponent>(uid, out var stretch) &&
               stretch.GeneratedRsiPath is { } generated &&
               generated.Equals(path);
    }

    private bool TryGetSoftSheet(EntityBounceState state, bool jumpsuitMode, out Image<Rgba32> sheet)
    {
        sheet = null!;
        if (_softAssets == null || state.SourceState == null)
            return false;

        return jumpsuitMode
            ? _softAssets.TryGetRsiSheet(state.SourceRsi, state.SourceState, out sheet)
            : _softAssets.TryGetHumanSheet(state.SourceState, out sheet);
    }

    private bool UsesHumanBreastMesh(EntityUid uid)
    {
        var species = CompOrNull<HumanoidAppearanceComponent>(uid)?.Species.Id ?? "Human";
        ErpOrganVisualPrototype? fallback = null;

        foreach (var proto in _proto.EnumeratePrototypes<ErpOrganVisualPrototype>())
        {
            if (proto.Slot != ErpOrganSlots.Breasts)
                continue;

            if (proto.Species.Count == 0)
            {
                fallback = proto;
                continue;
            }

            if (!proto.Species.Contains(species))
                continue;

            return BreastSoftAssets.IsHumanBreastRsi(new ResPath(proto.Rsi));
        }

        return fallback != null && BreastSoftAssets.IsHumanBreastRsi(new ResPath(fallback.Rsi));
    }

    private RsiDirection CurrentBreastDirection(TransformComponent xform)
    {
        var angle = (_xform.GetWorldRotation(xform) + _eye.CurrentEye.Rotation).Reduced().FlipPositive();
        return SpriteComponent.Layer.GetDirection(RsiDirectionType.Dir4, angle);
    }

    private static BreastSoftPose BuildSoftPose(
        EntityBounceState state,
        RsiDirection dir,
        int size,
        BreastBouncePreferences bounce,
        float sideAmt,
        bool jumpsuitMode,
        Vector2 floorPose,
        float lieAmount,
        float sag)
    {
        var sizeNorm = Math.Clamp(size, 1, 4) / 4f;
        // Overlay sway carries the bounce. Mesh deform only changes the shape,
        // so the travel stays under a pixel at the default slider.
        var bounceStrength = BreastBouncePreferences.Strength(bounce.Bounce, BreastBouncePreferences.MaxBounce);
        var amp = (0.62f + sizeNorm * 0.55f) * (0.6125f * bounceStrength);
        var sideTravel = 0.5125f * sideAmt;
        // Rest is the settled sag. Pose is the motion away from that rest, so a
        // standing south view returns to the drawn sprite.
        var rest = floorPose * sag;
        var leftTipY = Math.Clamp((state.TipLagY - rest.Y) * amp, -1.15f, 1.15f);
        var rightTipY = Math.Clamp((state.RightTipLagY - rest.Y) * amp, -1.15f, 1.15f);
        var leftSquash = Math.Clamp((state.TipLagY - rest.Y) / 1.35f, -1f, 1f);
        var rightSquash = Math.Clamp((state.RightTipLagY - rest.Y) / 1.35f, -1f, 1f);
        var leftRoll = Math.Clamp(state.Sim.Rot, -25f, 25f) * (MathF.PI / 180f) * 0.06f;
        var rightRoll = Math.Clamp(state.Right.Rot, -25f, 25f) * (MathF.PI / 180f) * 0.06f;

        var pose = new BreastSoftPose { South = dir == RsiDirection.South };

        if (dir == RsiDirection.South)
        {
            // South keeps the pose from before the two later edits. The spring
            // drive is shared with the side views, so south sideways travel is
            // scaled back to the earlier drive.
            const float southLateral = 16f / 200f;
            var southRootY = Math.Clamp((state.Sim.PosY - rest.Y) * amp * 0.18f, -0.45f, 0.45f);
            var southRootRightY = Math.Clamp((state.Right.PosY - rest.Y) * amp * 0.18f, -0.45f, 0.45f);
            var southRootX = Math.Clamp((state.Sim.PosX - rest.X) * amp * 0.22f * southLateral, -0.35f, 0.35f);
            var southRootRightX = Math.Clamp((state.Right.PosX - rest.X) * amp * 0.22f * southLateral, -0.35f, 0.35f);
            var southTipX = Math.Clamp((state.TipLagX - rest.X) * amp * sideTravel * southLateral, -0.85f, 0.85f);
            var southTipRightX = Math.Clamp((state.RightTipLagX - rest.X) * amp * sideTravel * southLateral, -0.85f, 0.85f);
            var southLeftY = Math.Clamp(leftTipY * 1.12f, -1.2f, 1.2f);
            var southRightY = Math.Clamp(rightTipY * 1.12f, -1.2f, 1.2f);
            var southLeftX = Math.Clamp(southTipX + (state.TipLagY - rest.Y) * amp * 0.05f, -0.85f, 0.85f);
            var southRightX = Math.Clamp(southTipRightX + (state.RightTipLagY - rest.Y) * amp * 0.05f, -0.85f, 0.85f);

            // On the back, looking up: the mass spreads outward and flattens.
            if (lieAmount > 0.01f)
            {
                var spread = lieAmount * (0.28f + sizeNorm * 0.22f);
                var flatten = 1f - lieAmount * 0.38f;
                southLeftX = Math.Clamp(southLeftX - spread, -0.95f, 0.95f);
                southRightX = Math.Clamp(southRightX + spread, -0.95f, 0.95f);
                southLeftY *= flatten;
                southRightY *= flatten;
                leftSquash += lieAmount * 0.55f;
                rightSquash += lieAmount * 0.5f;
            }

            pose.LeftRoot = new Vector2(southRootX, southRootY);
            pose.RightRoot = new Vector2(southRootRightX, southRootRightY);
            pose.LeftTip = new Vector2(southLeftX, southLeftY);
            pose.RightTip = new Vector2(southRightX, southRightY);
            pose.LeftRollRad = leftRoll;
            pose.RightRollRad = bounce.Synchronized ? rightRoll : -rightRoll;
            pose.LeftSquash = leftSquash;
            pose.RightSquash = rightSquash;
            return pose;
        }

        // Side view: +X on the east frame points away from the chest wall.
        // West uses the same magnitudes on the mirrored silhouette.
        // Both side views use the same mass. The east profile then follows the
        // west profile instead of the slower right spring.
        var sideSim = state.Sim;
        var sideTipLagY = state.TipLagY - rest.Y;
        var sideTipLagX = state.TipLagX - rest.X;
        var sidePosX = sideSim.PosX - rest.X;
        var sidePosY = sideSim.PosY - rest.Y;
        var outward = dir == RsiDirection.East ? 1f : -1f;
        var sideY = Math.Clamp(sideTipLagY * amp * 1.05f, -1.15f, 1.15f);
        var tipForward = Math.Clamp(
            sideY * 0.36f + sideTipLagX * amp * sideTravel * 0.55f * outward + sidePosX * amp * 0.18f * outward,
            -0.95f,
            0.95f);
        var sideSquash = Math.Clamp(sideTipLagY / 1.35f, -1f, 1f);
        var sideRootY = Math.Clamp(sidePosY * amp * 0.42f, -0.7f, 0.7f);

        // On the side, looking toward the floor: lean and compress toward the floor.
        if (lieAmount > 0.01f)
        {
            var lean = lieAmount * (0.4f + sizeNorm * 0.18f);
            sideY = Math.Clamp(sideY + floorPose.Y * lean, -1.15f, 1.15f);
            tipForward = Math.Clamp(tipForward + floorPose.X * lean * outward, -0.95f, 0.95f);
            sideSquash += lieAmount * 0.4f;
        }

        var rootForward = tipForward * 0.78f;
        var sideRoot = new Vector2(rootForward * outward, sideRootY);
        var sideTip = new Vector2(tipForward * outward, sideY);

        if (dir == RsiDirection.East)
        {
            pose.RightRoot = sideRoot;
            pose.RightTip = sideTip;
            pose.RightSquash = sideSquash;
        }
        else
        {
            pose.LeftRoot = sideRoot;
            pose.LeftTip = sideTip;
            pose.LeftSquash = sideSquash;
        }

        return pose;
    }

    private static int Quantize(Vector2 value)
        => ((int) MathF.Round(value.X * 40f) * 397) ^ (int) MathF.Round(value.Y * 40f);

    private void RestoreMeshLayer(EntityUid uid, SpriteComponent sprite, int layerIdx, EntityBounceState state)
    {
        if (!state.MeshActive)
            return;

        if (state.SourceState != null)
            _sprite.LayerSetRsi((uid, sprite), layerIdx, state.SourceRsi, state.SourceState);

        state.WarpTexture?.Dispose();
        state.WarpTexture = null;
        state.MeshActive = false;
        state.LastPoseKey = 0;
    }

    private void RestoreLayers(EntityUid uid, SpriteComponent sprite, EntityBounceState state)
    {
        foreach (var key in state.ActiveLayerKeys)
        {
            if (!_sprite.LayerMapTryGet((uid, sprite), key, out var idx, false))
                continue;

            RestoreMeshLayer(uid, sprite, idx, state);
            ResetLayer(uid, sprite, idx);
            _sprite.LayerSetVisible((uid, sprite), idx, true);
        }

        RemoveSplitLayers(uid, sprite);
        state.SplitActive = false;
    }

    private static void DisposeMesh(EntityBounceState state)
    {
        state.WarpTexture?.Dispose();
        state.WarpTexture = null;
        state.WarpImage?.Dispose();
        state.WarpImage = null;
        state.MeshActive = false;
        state.SplitLeftTexture?.Dispose();
        state.SplitLeftTexture = null;
        state.SplitRightTexture?.Dispose();
        state.SplitRightTexture = null;
        state.PendingSplitDisposeLeft?.Dispose();
        state.PendingSplitDisposeLeft = null;
        state.PendingSplitDisposeRight?.Dispose();
        state.PendingSplitDisposeRight = null;
        state.SplitLeftImage?.Dispose();
        state.SplitLeftImage = null;
        state.SplitRightImage?.Dispose();
        state.SplitRightImage = null;
        state.SplitActive = false;
        state.LastSplitKey = 0;
    }

    private void ApplyVisual(
        EntityUid uid,
        SpriteComponent sprite,
        int layerIdx,
        BreastPhysicsSim sim,
        Vector2 rest,
        bool sideView,
        float sideAmt,
        bool jumpsuitMode,
        RsiDirection dir,
        Vector2 floorPose,
        float lieAmount,
        float southShift = 0f)
    {
        // Overlay sway is the original motion. Rest sag is subtracted so the
        // authored sprite stays put while standing still.
        var simY = sim.PosY - rest.Y;
        var simX = sim.PosX - rest.X;
        var yScale = jumpsuitMode ? DisplayScaleY * 0.9f : DisplayScaleY;
        var maxY = jumpsuitMode ? MaxDisplayY * 0.85f : MaxDisplayY;
        var y = Math.Clamp(simY * yScale, -maxY, maxY);
        var maxX = MaxDisplayX * 0.525f * sideAmt * (jumpsuitMode ? 0.85f : 1f);
        var rawX = simX * DisplayScaleX * (sideView ? 0.92f : 0.78f);
        // Ease into the travel limit so a side step does not clip to a hard stop.
        var x = maxX * MathF.Tanh(rawX / MathF.Max(maxX, 0.0001f));
        var rotX = x;
        if (dir == RsiDirection.South)
        {
            // The whole south overlay still eases west and east. The sway is
            // already lagged and well under a pixel, so it is added on top of
            // the softer spring instead of being clamped to a full pixel.
            x += southShift;
        }

        // Floor lean stays in sprite space. Layer +Y is up, pose +Y is down.
        var lean = lieAmount * (jumpsuitMode ? 0.012f : 0.02f);
        x += floorPose.X * lean;
        y += floorPose.Y * lean;

        var strain = Math.Clamp(simY / 1.5f, -1f, 1f);
        var rate = Math.Clamp(sim.VelY / 3f, -1f, 1f);
        var squashAmt = jumpsuitMode ? 0.08f : 0.12f;
        var rateAmt = jumpsuitMode ? 0.04f : 0.06f;
        var squash = strain * squashAmt + rate * rateAmt;
        if (lieAmount > 0.01f && dir == RsiDirection.South)
            squash += lieAmount * 0.1f;
        else if (lieAmount > 0.01f && sideView)
            squash += lieAmount * 0.08f;

        var scaleY = Math.Clamp(1f - squash, jumpsuitMode ? 0.86f : 0.78f, jumpsuitMode ? 1.14f : 1.22f);
        var scaleX = Math.Clamp(1f / Math.Max(scaleY, 0.7f), jumpsuitMode ? 0.88f : 0.82f, jumpsuitMode ? 1.16f : 1.28f);
        if (lieAmount > 0.01f && dir == RsiDirection.South)
            scaleX = Math.Clamp(scaleX + lieAmount * 0.08f, 0.82f, 1.28f);

        var hang = (1f - scaleY) * (jumpsuitMode ? 0.012f : 0.018f);
        var rotDeg = Math.Clamp(sim.Rot * 0.22f + rotX * 40f, jumpsuitMode ? -4.5f : -5.5f, jumpsuitMode ? 4.5f : 5.5f);
        if (sideView)
            rotDeg *= 0.45f;

        _sprite.LayerSetOffset((uid, sprite), layerIdx, new Vector2(x, -y - hang));
        _sprite.LayerSetScale((uid, sprite), layerIdx, new Vector2(scaleX, scaleY));
        _sprite.LayerSetRotation((uid, sprite), layerIdx, Angle.FromDegrees(rotDeg));
    }

    private void ClearEntity(EntityUid uid, SpriteComponent sprite)
    {
        if (!_states.TryGetValue(uid, out var state))
            return;

        RestoreLayers(uid, sprite, state);
        DisposeMesh(state);
        RemoveSplitLayers(uid, sprite);

        state.Sim.Reset();
        state.Right.Reset();
        state.WalkPhase = 0f;
        state.SouthSway = 0f;
        state.SouthSwayVel = 0f;
        state.TipLagY = 0f;
        state.TipLagX = 0f;
        state.TipVelY = 0f;
        state.TipVelX = 0f;
        state.RightTipLagY = 0f;
        state.RightTipLagX = 0f;
        state.RightTipVelY = 0f;
        state.RightTipVelX = 0f;
        state.SmoothedVelocity = Vector2.Zero;
        state.LastSmoothedVelocity = Vector2.Zero;
        state.HasMotionSample = false;
        state.ActiveLayerKeys.Clear();
        _states.Remove(uid);
    }

    private void ResetLayer(EntityUid uid, SpriteComponent sprite, int layerIdx)
    {
        _sprite.LayerSetOffset((uid, sprite), layerIdx, Vector2.Zero);
        _sprite.LayerSetScale((uid, sprite), layerIdx, Vector2.One);
        _sprite.LayerSetRotation((uid, sprite), layerIdx, Angle.Zero);
    }

    private EntityBounceState GetState(EntityUid uid)
    {
        if (!_states.TryGetValue(uid, out var state))
        {
            state = new EntityBounceState();
            _states[uid] = state;
        }

        return state;
    }
}

internal sealed class EntityBounceState
{
    public readonly BreastPhysicsSim Sim = new();
    public readonly BreastPhysicsSim Right = new();
    public readonly List<string> ActiveLayerKeys = [];
    public bool JumpsuitMode;
    public float WalkPhase;
    public float SouthSway;
    public float SouthSwayVel;
    public float LastYaw;
    public Vector2 LastVelocity;
    public Vector2 SmoothedVelocity;
    public Vector2 LastSmoothedVelocity;
    public bool HasMotionSample;
    public float TipLagY;
    public float TipLagX;
    public float TipVelY;
    public float TipVelX;
    public float RightTipLagY;
    public float RightTipLagX;
    public float RightTipVelY;
    public float RightTipVelX;
    public bool MeshActive;
    public int LastPoseKey;
    public ResPath SourceRsi;
    public string? SourceState;
    public string? EnvelopeState;
    public OwnedTexture? WarpTexture;
    public Image<Rgba32>? WarpImage;
    public bool SplitActive;
    public int LastSplitKey;
    public OwnedTexture? SplitLeftTexture;
    public OwnedTexture? SplitRightTexture;
    public OwnedTexture? PendingSplitDisposeLeft;
    public OwnedTexture? PendingSplitDisposeRight;
    public Image<Rgba32>? SplitLeftImage;
    public Image<Rgba32>? SplitRightImage;
}

internal sealed class BreastPhysicsSim
{
    public float BounceY;
    public float VelY;
    public float BounceX;
    public float VelX;
    public float BounceRot;
    public float VelRot;
    public float PosY;
    public float PosX;
    public float Rot;

    public void Reset()
    {
        BounceY = VelY = BounceX = VelX = BounceRot = VelRot = 0f;
        PosY = PosX = Rot = 0f;
    }
}
