using System.Numerics;
using Content.Shared._CitadelStation.SubGrid.Arc;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace Content.Client._CitadelStation.SubGrid.Arc;

/// <summary>Draws the arc path: a glowing beam between every pair of linked stops.</summary>
public sealed class ArcPathOverlay : Overlay
{
    private readonly IEntityManager _entMan;
    private readonly SharedTransformSystem _transform;
    private readonly IGameTiming _timing;

    // Under walls / objects and under the FOV mask: you only see the beam where you could see the floor.
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    private static readonly Color Core = Color.FromHex("#9ef3ff");
    private static readonly Color Glow = Color.FromHex("#3ab8ff");

    public ArcPathOverlay(IEntityManager entMan, IGameTiming timing)
    {
        _entMan = entMan;
        _timing = timing;
        _transform = entMan.System<SharedTransformSystem>();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var pulse = 0.65f + 0.35f * MathF.Sin((float) _timing.RealTime.TotalSeconds * 3f);

        var query = _entMan.EntityQueryEnumerator<ArcStopComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var stop, out var xform))
        {
            if (xform.MapID != args.MapId)
                continue;

            var a = _transform.GetWorldPosition(xform);
            foreach (var other in stop.Links)
            {
                // Each link once.
                if (other.Id < uid.Id || !_entMan.TryGetComponent(other, out TransformComponent? otherXform))
                    continue;
                if (otherXform.MapID != args.MapId)
                    continue;

                var b = _transform.GetWorldPosition(otherXform);
                var bounds = new Box2(Vector2.Min(a, b), Vector2.Max(a, b)).Enlarged(1f);
                if (!bounds.Intersects(args.WorldAABB))
                    continue;

                DrawBeam(handle, a, b, pulse);
            }
        }
    }

    private static void DrawBeam(DrawingHandleWorld handle, Vector2 a, Vector2 b, float pulse)
    {
        var dir = b - a;
        var len = dir.Length();
        if (len < 0.01f)
            return;

        var normal = new Vector2(-dir.Y, dir.X) / len;

        // Soft glow: a few parallel lines fading outwards, then the bright core.
        for (var i = 3; i >= 1; i--)
        {
            var offset = normal * (0.05f * i);
            var color = Glow.WithAlpha(0.12f * pulse * (4 - i));
            handle.DrawLine(a + offset, b + offset, color);
            handle.DrawLine(a - offset, b - offset, color);
        }

        handle.DrawLine(a, b, Core.WithAlpha(0.9f * pulse));
    }
}

public sealed class ArcPathOverlaySystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private ArcPathOverlay? _overlay;

    public override void Initialize()
    {
        base.Initialize();
        _overlay = new ArcPathOverlay(EntityManager, _timing);
        _overlays.AddOverlay(_overlay);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        if (_overlay != null)
            _overlays.RemoveOverlay(_overlay);
    }
}
