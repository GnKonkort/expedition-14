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
using Robust.Shared.ContentPack;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._Arcane.ERP.OrgansAppearance;

/// <summary>
/// Breast bounce spring. Nude human breasts and the matching jumpsuit cloth
/// overlay use UV mesh deformation. Other species still move the layer as a whole.
/// Armor/hardsuits suppress by default. Worn items can also carry
/// <see cref="ErpBreastBounceModifierComponent"/> or the tags
/// ErpBreastBounceDisable / ErpBreastBounceDampen.
/// Soft-chest principle: Body Soft Physics by SANGUO / Sideria
/// (https://github.com/sanguodxj-byte/Bodyphysics). See docs/soft-body-deform/ATTRIBUTION.md.
/// </summary>
public sealed class ErpBreastBounceSystem : EntitySystem
{
    private const string BreastLayerKey = "erp_breasts";
    private const string OuterClothingSlot = "outerClothing";
    private const float DampenTagMultiplier = 0.4f;

    private static readonly ProtoId<TagPrototype> HardsuitTag = "Hardsuit";
    private static readonly ProtoId<TagPrototype> BounceDisableTag = "ErpBreastBounceDisable";
    private static readonly ProtoId<TagPrototype> BounceDampenTag = "ErpBreastBounceDampen";

    private const float DisplayScaleY = 0.034f;
    private const float DisplayScaleX = 0.028f;
    private const float MaxDisplayY = 0.055f;
    private const float MaxDisplayX = 0.028f;

    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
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

            var prevVel = state.LastVelocity;
            var motion = Vector2.Lerp(state.LastVelocity, vel, 0.55f) * dt;
            var accel = vel - prevVel;
            state.LastVelocity = vel;

            var size = Math.Clamp(breastCfg.Size, 1, 4);
            var sizeNorm = size / 4f;
            var bounceAmt = bounce.Bounce;
            var sideAmt = bounce.SideBounce;

            var intensity = sizeNorm * (0.55f + bounceAmt * 1.8f);
            // Overlay must not permanently sag away from the suit hole.
            var weight = jumpsuitMode ? 0f : sizeNorm * 0.7f * (0.25f + bounceAmt * 0.45f);
            var floppiness = Math.Clamp(0.25f + bounceAmt * 0.55f, 0.15f, 0.85f);

            var walkSpeed = Math.Clamp(vel.Length(), 0f, 6.5f);
            state.WalkPhase += dt * (4.8f + walkSpeed * 2.4f);

            var vertVel = vel.Y;
            if ((state.LastVertVel <= 0f && vertVel > 0.05f) ||
                (state.LastVertVel < -0.05f && MathF.Abs(vertVel) < 0.02f))
            {
                state.RandomLean = _random.Next(2) == 0 ? -1 : 1;
            }

            state.LastVertVel = vertVel;

            var breastDir = CurrentBreastDirection(xform);
            var sideView = breastDir is RsiDirection.East or RsiDirection.West;
            var yawImpulse = -(yawDelta / 0.35f) * intensity;

            TickOne(
                state.Sim,
                motion,
                accel,
                walkSpeed,
                state.WalkPhase,
                yawImpulse,
                intensity,
                weight,
                floppiness,
                sideView ? 0f : sideAmt,
                state.RandomLean,
                dt);

            foreach (var key in _layerKeyScratch)
            {
                if (!_sprite.LayerMapTryGet((uid, sprite), key, out var layerIdx, false))
                    continue;

                if (TryApplyHumanMesh(uid, sprite, layerIdx, state, breastCfg.Size, bounce, sideAmt, dt, jumpsuitMode, breastDir, walkSpeed))
                    continue;

                if (state.MeshActive)
                    RestoreMeshLayer(uid, sprite, layerIdx, state);

                if (jumpsuitMode)
                {
                    ResetLayer(uid, sprite, layerIdx);
                    continue;
                }

                ApplyVisual(uid, sprite, layerIdx, state.Sim, sideView, sideAmt, jumpsuitMode);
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
            if (!_sprite.LayerMapTryGet((uid, sprite), BreastLayerKey, out var breastIdx, false) ||
                !sprite[breastIdx].Visible)
                return false;

            keysOut.Add(BreastLayerKey);
            return true;
        }

        if (!TryComp<ErpJumpsuitStretchComponent>(uid, out var stretch) ||
            string.IsNullOrEmpty(stretch.BounceLayerKeyActive))
            return false;

        var key = stretch.BounceLayerKeyActive;
        if (!_sprite.LayerMapTryGet((uid, sprite), key, out var idx, false) || !sprite[idx].Visible)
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
            }

            state.ActiveLayerKeys.RemoveAt(i);
        }

        foreach (var key in active)
        {
            if (!state.ActiveLayerKeys.Contains(key))
                state.ActiveLayerKeys.Add(key);
        }
    }

    private static void TickOne(
        BreastPhysicsSim sim,
        Vector2 motion,
        Vector2 accel,
        float walkSpeed,
        float walkPhase,
        float yawImpulse,
        float bounceIntensity,
        float breastWeight,
        float floppiness,
        float sideAmt,
        int leanSign,
        float dt)
    {
        // Walk bounce follows planar speed so south, west, and east keep the same stride.
        var targetY = breastWeight;
        targetY += Math.Clamp(accel.Y, -8f, 8f) * bounceIntensity * 0.18f;

        var f2 = MathF.Max(1f, walkSpeed * walkSpeed);
        targetY += MathF.Cos(walkPhase * 0.6662f + MathF.PI) * 0.45f * walkSpeed * 0.55f / f2 * bounceIntensity * 2.2f;
        targetY += MathF.Sin(walkPhase) * walkSpeed * 0.085f * bounceIntensity;
        targetY += MathF.Sin(walkPhase * 0.5f) * walkSpeed * 0.04f * bounceIntensity;

        var targetX = -yawImpulse / 10f * (0.35f + sideAmt * 0.65f);
        targetX += motion.X * bounceIntensity * 4f * (0.25f + sideAmt * 0.75f);
        targetX += Math.Clamp(accel.X, -8f, 8f) * bounceIntensity * 0.08f * (0.35f + sideAmt);

        var targetRot = yawImpulse * 0.85f;
        targetRot += (motion.Y + motion.X * 0.35f) * bounceIntensity * 2.5f * leanSign;

        var percent = floppiness;
        var bounceAmount = Math.Clamp(0.45f * (1f - percent) + 0.15f, 0.15f, 0.6f);
        var delta = 2.25f - bounceAmount;

        var distanceFromMin = MathF.Abs(sim.BounceY + 1.5f) * 0.5f;
        var distanceFromMax = MathF.Abs(sim.BounceY - 2.65f) * 0.5f;
        if (sim.BounceY < -0.5f)
            targetY += distanceFromMin;
        if (sim.BounceY > 2.5f)
            targetY -= distanceFromMax;

        targetY = Math.Clamp(targetY, -1.5f, 2.5f);
        targetX = Math.Clamp(targetX, -1.2f, 1.2f);
        targetRot = Math.Clamp(targetRot, -25f, 25f);

        var tickScale = Math.Clamp(dt * 20f, 0.35f, 1.6f);

        sim.VelY = Lerp(sim.VelY, (targetY - sim.BounceY) * delta, bounceAmount);
        sim.BounceY += sim.VelY * percent * 1.1625f * tickScale;

        sim.VelX = Lerp(sim.VelX, (targetX - sim.BounceX) * delta, bounceAmount);
        sim.BounceX += sim.VelX * percent * tickScale;

        sim.VelRot = Lerp(sim.VelRot, (targetRot - sim.BounceRot) * delta, bounceAmount);
        sim.BounceRot += sim.VelRot * percent * tickScale;

        sim.PosY = sim.BounceY;
        sim.PosX = sim.BounceX;
        sim.Rot = sim.BounceRot;

        if (sim.PosY < -0.45f)
            sim.PosY = -0.45f;
        if (sim.PosY > 1.15f)
        {
            sim.PosY = 1.15f;
            sim.VelY = 0f;
        }
    }

    private bool TryApplyHumanMesh(
        EntityUid uid,
        SpriteComponent sprite,
        int layerIdx,
        EntityBounceState state,
        int size,
        BreastBouncePreferences bounce,
        float sideAmt,
        float dt,
        bool jumpsuitMode,
        RsiDirection dir,
        float walkSpeed)
    {
        if (_softAssets == null)
            return false;

        if (!TryCaptureSoftSource(uid, sprite, layerIdx, state, size, jumpsuitMode))
            return false;

        var pose = BuildSoftPose(state, dir, size, bounce, sideAmt, dt, jumpsuitMode);
        // At rest the engine's RSI already picks the facing. Replacing it with a
        // single warped frame made the nude breasts look stuck or wrong.
        if (dir == RsiDirection.North || pose.Magnitude < 0.08f)
        {
            if (state.MeshActive)
                RestoreMeshLayer(uid, sprite, layerIdx, state);

            ResetLayer(uid, sprite, layerIdx);
            return true;
        }

        if (!TryGetSoftSheet(state, jumpsuitMode, out var sheet))
            return false;

        if (state.EnvelopeState == null ||
            !BreastSoftEnvelope.TryGet(state.EnvelopeState, dir, out var envelope))
        {
            return false;
        }

        // Keep the tip on the breast edge. A wider envelope left the cloth outline
        // with only a fraction of the tip travel, so the suit barely changed.
        if (jumpsuitMode)
            envelope = envelope.Expanded(1f);

        state.WarpImage ??= new Image<Rgba32>(BreastSoftWarp.FrameSize, BreastSoftWarp.FrameSize);
        BreastSoftWarp.Warp(sheet, dir, envelope, pose, state.WarpImage);

        var poseKey = HashCode.Combine(
            (int) dir,
            state.SourceRsi.ToString(),
            Quantize(pose.LeftTip),
            Quantize(pose.RightTip),
            Quantize(pose.LeftRoot),
            Quantize(pose.RightRoot),
            (int) (pose.LeftRollRad * 1000f),
            (int) (pose.LeftSquash * 1000f));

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

        ResetLayer(uid, sprite, layerIdx);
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
                if (!BreastSoftAssets.IsJumpsuitOverlayRsi(rsi.Path))
                    return false;
            }
            else if (!BreastSoftAssets.IsHumanBreastRsi(rsi.Path))
            {
                return false;
            }

            state.SourceRsi = rsi.Path;
            state.SourceState = jumpsuitMode ? "equipped" : stateName;
            state.EnvelopeState = jumpsuitMode ? BreastSoftAssets.SizeState(size) : stateName;
            return true;
        }

        if (!state.MeshActive || state.SourceState == null || state.EnvelopeState == null)
            return false;

        return jumpsuitMode
            ? BreastSoftAssets.IsJumpsuitOverlayRsi(state.SourceRsi)
            : BreastSoftAssets.IsHumanBreastRsi(state.SourceRsi);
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
        float dt,
        bool jumpsuitMode)
    {
        var follow = 1f - MathF.Exp(-dt * 11f);
        state.TipLagY = Lerp(state.TipLagY, state.Sim.PosY, follow);
        state.TipLagX = Lerp(state.TipLagX, state.Sim.PosX, follow);

        var sizeNorm = Math.Clamp(size, 1, 4) / 4f;
        var amp = (1.05f + sizeNorm * 1.15f) * (0.5f + bounce.Bounce * 0.95f);
        // Suit cloth is a flat fill, so only the outline shows the motion.
        // Give the clothed tips enough travel to move that outline by whole pixels.
        if (jumpsuitMode)
            amp *= 1.85f;
        var tipY = Math.Clamp(state.TipLagY * amp, -2.55f, 2.55f);
        var rootY = Math.Clamp(state.Sim.PosY * amp * 0.36f, -1.2f, 1.2f);
        var tipX = Math.Clamp(state.TipLagX * amp * (0.28f + sideAmt * 0.55f), -1.9f, 1.9f);
        var rootX = Math.Clamp(state.Sim.PosX * amp * 0.2f * sideAmt, -0.8f, 0.8f);
        var squash = Math.Clamp(state.Sim.PosY / 1.5f, -1f, 1f);
        var roll = Math.Clamp(state.Sim.Rot, -25f, 25f) * (MathF.PI / 180f) * 0.045f;

        var pose = new BreastSoftPose { South = dir == RsiDirection.South };

        if (dir == RsiDirection.South)
        {
            // Front view is only a few pixels tall, so give the tips a bit more travel.
            var southTipY = Math.Clamp(tipY * 1.18f, -2.7f, 2.7f);
            var southTipX = Math.Clamp(tipX + state.TipLagY * amp * 0.12f, -1.9f, 1.9f);
            pose.LeftRoot = new Vector2(rootX, rootY);
            pose.RightRoot = new Vector2(rootX, rootY);
            pose.LeftTip = new Vector2(southTipX, southTipY);
            pose.RightTip = bounce.Synchronized
                ? pose.LeftTip
                : new Vector2(southTipX * 0.82f, southTipY * 0.9f);
            pose.LeftRollRad = roll;
            pose.RightRollRad = bounce.Synchronized ? roll : -roll * 0.85f;
            pose.LeftSquash = squash;
            pose.RightSquash = bounce.Synchronized ? squash : squash * 0.9f;
            return pose;
        }

        // Side view: +X on the east frame points away from the chest wall.
        // West uses the same magnitudes on the mirrored silhouette.
        var outward = dir == RsiDirection.East ? 1f : -1f;
        var sideY = Math.Clamp(tipY * 1.08f, -2.55f, 2.55f);
        var tipForward = Math.Clamp(sideY * 0.55f + tipX * 0.45f * outward + state.Sim.PosX * amp * 0.2f * outward, -2.1f, 2.1f);
        var rootForward = tipForward * 0.32f;
        var sideRoot = new Vector2(rootForward * outward, rootY);
        var sideTip = new Vector2(tipForward * outward, sideY);

        if (dir == RsiDirection.East)
        {
            pose.RightRoot = sideRoot;
            pose.RightTip = sideTip;
        }
        else
        {
            pose.LeftRoot = sideRoot;
            pose.LeftTip = sideTip;
        }

        return pose;
    }

    private static int Quantize(Vector2 value)
        => ((int) MathF.Round(value.X * 20f) * 397) ^ (int) MathF.Round(value.Y * 20f);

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
        }
    }

    private static void DisposeMesh(EntityBounceState state)
    {
        state.WarpTexture?.Dispose();
        state.WarpTexture = null;
        state.WarpImage?.Dispose();
        state.WarpImage = null;
        state.MeshActive = false;
    }

    private void ApplyVisual(
        EntityUid uid,
        SpriteComponent sprite,
        int layerIdx,
        BreastPhysicsSim sim,
        bool sideView,
        float sideAmt,
        bool jumpsuitMode)
    {
        // Breast overlay is cloth-only — full spring is fine; body suit never moves.
        var yScale = jumpsuitMode ? DisplayScaleY * 0.9f : DisplayScaleY;
        var maxY = jumpsuitMode ? MaxDisplayY * 0.85f : MaxDisplayY;
        var y = Math.Clamp(sim.PosY * yScale, -maxY, maxY);
        var maxX = sideView
            ? (jumpsuitMode ? 0.008f : 0.01f)
            : MaxDisplayX * (0.4f + sideAmt * 0.6f) * (jumpsuitMode ? 0.85f : 1f);
        var x = sideView ? 0f : Math.Clamp(sim.PosX * DisplayScaleX, -maxX, maxX);

        var strain = Math.Clamp(sim.PosY / 1.5f, -1f, 1f);
        var rate = Math.Clamp(sim.VelY / 3f, -1f, 1f);
        var squashAmt = jumpsuitMode ? 0.08f : 0.12f;
        var rateAmt = jumpsuitMode ? 0.04f : 0.06f;
        var squash = strain * squashAmt + rate * rateAmt;
        var scaleY = Math.Clamp(1f - squash, jumpsuitMode ? 0.86f : 0.78f, jumpsuitMode ? 1.14f : 1.22f);
        var scaleX = Math.Clamp(1f / Math.Max(scaleY, 0.7f), jumpsuitMode ? 0.88f : 0.82f, jumpsuitMode ? 1.16f : 1.28f);

        var hang = (1f - scaleY) * (jumpsuitMode ? 0.012f : 0.018f);
        var rotDeg = sideView
            ? 0f
            : Math.Clamp(sim.Rot * 0.22f + x * 40f, jumpsuitMode ? -4f : -5f, jumpsuitMode ? 4f : 5f);

        _sprite.LayerSetOffset((uid, sprite), layerIdx, new Vector2(x, -y - hang));
        _sprite.LayerSetScale((uid, sprite), layerIdx, new Vector2(scaleX, scaleY));
        _sprite.LayerSetRotation((uid, sprite), layerIdx, Angle.FromDegrees(rotDeg));
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * Math.Clamp(t, 0f, 1f);

    private void ClearEntity(EntityUid uid, SpriteComponent sprite)
    {
        if (!_states.TryGetValue(uid, out var state))
            return;

        RestoreLayers(uid, sprite, state);
        DisposeMesh(state);

        state.Sim.Reset();
        state.WalkPhase = 0f;
        state.TipLagY = 0f;
        state.TipLagX = 0f;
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
    public readonly List<string> ActiveLayerKeys = [];
    public bool JumpsuitMode;
    public float WalkPhase;
    public float LastYaw;
    public float LastVertVel;
    public int RandomLean = 1;
    public Vector2 LastVelocity;
    public float TipLagY;
    public float TipLagX;
    public bool MeshActive;
    public int LastPoseKey;
    public ResPath SourceRsi;
    public string? SourceState;
    public string? EnvelopeState;
    public OwnedTexture? WarpTexture;
    public Image<Rgba32>? WarpImage;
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
