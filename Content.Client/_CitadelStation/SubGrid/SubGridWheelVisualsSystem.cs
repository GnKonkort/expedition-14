using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Client.GameObjects;

namespace Content.Client._CitadelStation.SubGrid;

/// <summary>Turns the wheel sprite layer around its own centre to show the car's steering angle.</summary>
public sealed class SubGridWheelVisualsSystem : EntitySystem
{
    [Dependency] private readonly SpriteSystem _sprite = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SubGridWheelComponent, AfterAutoHandleStateEvent>(OnState);
    }

    private void OnState(Entity<SubGridWheelComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (!TryComp(ent, out SpriteComponent? sprite))
            return;

        if (!_sprite.LayerMapTryGet((ent, sprite), SubGridWheelLayers.Wheel, out var layer, false))
            return;

        _sprite.LayerSetRotation((ent, sprite), layer, new Angle(ent.Comp.Steer));
    }
}
