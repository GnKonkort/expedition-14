using System.Numerics;
using Content.Server.Atmos;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Maps;
using Content.Shared._CitadelStation.SubGrid.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._CitadelStation.SubGrid.Systems;

/// <summary>
/// SubGrid atmosphere coupling.
/// <list type="bullet">
/// <item><b>Sealed</b> tiles (not reachable from outside through non-airtight directions) are
/// simulated by the SubGrid's own <see cref="GridAtmosphereComponent"/> exactly like a normal grid.</item>
/// <item><b>Exposed</b> tiles share the <i>same</i> <see cref="GasMixture"/> instance as whatever is
/// under their centre: the host grid tile (station / shuttle / planet surface), or the map atmosphere
/// when nothing is there (space / planet air). Each tile resolves independently, so a pad half inside a
/// station and half in space is half station air, half vacuum. Exposed tiles are isolated from the
/// SubGrid's LINDA — the host grid simulates the shared air, including host airtight blockers.</item>
/// </list>
/// Transitions conserve gas: a sealed room that opens dumps its air into the host tiles underneath;
/// a room that closes starts with a copy of the air that was there.
/// </summary>
public sealed class SubGridAtmosSystem : EntitySystem
{
    [Dependency] private readonly AtmosphereSystem _atmos = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IMapManager _mapManager = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ITileDefinitionManager _tileDefs = default!;

    /// <summary>Full re-classification / shell refresh interval while nothing changes.</summary>
    private static readonly TimeSpan SyncInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>Moles delta on a shared tile that we treat as "someone touched it" and excite the host.</summary>
    private const float ExciteMolesDelta = 0.01f;

    private static readonly AtmosDirection[] Cardinals =
    {
        AtmosDirection.North,
        AtmosDirection.South,
        AtmosDirection.East,
        AtmosDirection.West,
    };

    private sealed class HostLink
    {
        public GridAtmosphereComponent? HostAtmos;
        public TileAtmosphere? HostTile;
        public float LastMoles;
    }

    private sealed class State
    {
        /// <summary>Exposed tiles whose <see cref="TileAtmosphere.Air"/> currently aliases host air.</summary>
        public readonly Dictionary<Vector2i, HostLink> Exposed = new();
        public bool Dirty = true;
        public TimeSpan NextSync;
        public Vector2 LastWorldPos;
        public Angle LastWorldRot;
        public bool HasPose;
    }

    private readonly Dictionary<EntityUid, State> _states = new();

    private List<Entity<MapGridComponent>> _gridsBuffer = new();
    private readonly List<Entity<MapGridComponent>> _candidates = new();
    private readonly HashSet<Vector2i> _floorTiles = new();
    private readonly HashSet<Vector2i> _exposedNow = new();
    private readonly Queue<Vector2i> _flood = new();
    private readonly List<Vector2i> _removeBuffer = new();

    public override void Initialize()
    {
        base.Initialize();

        // Isolation must happen before LINDA runs each tick.
        UpdatesBefore.Add(typeof(AtmosphereSystem));

        SubscribeLocalEvent<AirtightChanged>(OnAirtightChanged);
        SubscribeLocalEvent<TileChangedEvent>(OnTileChanged);
    }

    public void OnSubGridStartup(Entity<SubGridComponent> ent)
    {
        var atmos = EnsureComp<GridAtmosphereComponent>(ent);
        atmos.Simulated = true;
        GetState(ent).Dirty = true;
    }

    /// <summary>Called by <see cref="SubGridSystem"/> (it owns the ComponentShutdown subscription).</summary>
    public void OnSubGridShutdown(EntityUid uid)
    {
        _states.Remove(uid);
    }

    private void OnAirtightChanged(ref AirtightChanged ev)
    {
        if (_states.TryGetValue(ev.Position.Grid, out var state))
            state.Dirty = true;
    }

    private void OnTileChanged(ref TileChangedEvent args)
    {
        if (_states.TryGetValue(args.Entity.Owner, out var state))
            state.Dirty = true;
    }

    private State GetState(EntityUid uid)
    {
        if (!_states.TryGetValue(uid, out var state))
        {
            state = new State();
            _states[uid] = state;
        }

        return state;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<SubGridComponent, MapGridComponent, TransformComponent, GridAtmosphereComponent>();
        while (query.MoveNext(out var uid, out var sub, out var grid, out var xform, out var atmos))
        {
            if (xform.MapUid is not { } mapUid || xform.MapID == MapId.Nullspace)
                continue;

            var state = GetState(uid);

            // Legacy builds toggled this off for open pads; sealed rooms need it on.
            if (!atmos.Simulated)
                atmos.Simulated = true;

            var (worldPos, worldRot) = _transform.GetWorldPositionRotation(xform);
            var moved = !state.HasPose
                        || (worldPos - state.LastWorldPos).LengthSquared() > 0.0001f
                        || Math.Abs((worldRot - state.LastWorldRot).Theta) > 0.0005;
            var periodic = now >= state.NextSync;

            if (state.Dirty || periodic)
            {
                Reclassify(uid, sub, grid, xform, atmos, mapUid, state);
                state.Dirty = false;
            }

            if (moved || periodic)
            {
                RelinkExposed(uid, sub, grid, xform, atmos, mapUid, state);
                state.LastWorldPos = worldPos;
                state.LastWorldRot = worldRot;
                state.HasPose = true;
            }

            if (periodic)
            {
                RefreshShells(uid, sub, grid, xform, mapUid, atmos);
                state.NextSync = now + SyncInterval;
            }

            IsolateExposed(atmos, state);
        }
    }

    #region Classification

    private void Reclassify(
        EntityUid uid,
        SubGridComponent sub,
        MapGridComponent grid,
        TransformComponent xform,
        GridAtmosphereComponent atmos,
        EntityUid mapUid,
        State state)
    {
        CollectFloorTiles(uid, grid);
        ComputeExposed(uid, grid, atmos);

        // Exposed -> sealed (door closed / wall finished): room keeps a copy of the air that was there.
        _removeBuffer.Clear();
        foreach (var indices in state.Exposed.Keys)
        {
            if (!_exposedNow.Contains(indices))
                _removeBuffer.Add(indices);
        }

        foreach (var indices in _removeBuffer)
        {
            state.Exposed.Remove(indices);
            if (!_floorTiles.Contains(indices) || !atmos.Tiles.TryGetValue(indices, out var tile))
                continue;

            MakeSealed(uid, grid, atmos, tile);
        }

        // Sealed -> exposed (door opened / hull breached): dump own air into whatever is underneath.
        var candidatesReady = false;
        foreach (var indices in _exposedNow)
        {
            if (state.Exposed.ContainsKey(indices))
                continue;

            if (!candidatesReady)
            {
                CollectCandidates(uid, sub, grid, xform);
                candidatesReady = true;
            }

            var tile = GetOrCreateTile(uid, atmos, indices);
            DetachFromMapTiles(atmos, tile);

            var link = new HostLink();
            var target = ResolveTarget(uid, grid, indices, mapUid, link, out var space);

            if (tile.Air is { Immutable: false } own && !ReferenceEquals(own, target))
                _atmos.Merge(target, own);

            AliasTile(tile, target, space, link);
            state.Exposed[indices] = link;
            ExciteHost(link);
        }

        // Sealed tiles that inherited legacy proxy state need a real simulated mixture.
        foreach (var indices in _floorTiles)
        {
            if (_exposedNow.Contains(indices))
                continue;
            if (!atmos.Tiles.TryGetValue(indices, out var tile) || !tile.MapAtmosphere)
                continue;

            DetachFromMapTiles(atmos, tile);
            tile.Air = null;
            tile.AirArchived = null;
            tile.Space = false;
            _atmos.InvalidateTile((uid, atmos), indices);
        }
    }

    private void CollectFloorTiles(EntityUid uid, MapGridComponent grid)
    {
        _floorTiles.Clear();
        var enumerator = _map.GetAllTilesEnumerator(uid, grid);
        while (enumerator.MoveNext(out var tileRefNullable))
        {
            if (tileRefNullable is not { } tileRef || tileRef.Tile.IsEmpty)
                continue;

            var def = (ContentTileDefinition) _tileDefs[tileRef.Tile.TypeId];
            if (def.MapAtmosphere)
                continue;

            _floorTiles.Add(tileRef.GridIndices);
        }
    }

    /// <summary>
    /// Flood-fill from exterior seeds through non-airtight directions. Reached floor tiles are exposed.
    /// </summary>
    private void ComputeExposed(EntityUid uid, MapGridComponent grid, GridAtmosphereComponent atmos)
    {
        _exposedNow.Clear();
        _flood.Clear();

        foreach (var indices in _floorTiles)
        {
            if (!IsExteriorSeed(uid, grid, indices))
                continue;

            _flood.Enqueue(indices);
            _exposedNow.Add(indices);
        }

        while (_flood.TryDequeue(out var current))
        {
            foreach (var dir in Cardinals)
            {
                if (_atmos.IsTileAirBlocked(uid, current, dir, grid))
                    continue;

                var neighbor = current.Offset(dir);
                if (!_floorTiles.Contains(neighbor))
                    continue;

                if (_atmos.IsTileAirBlocked(uid, neighbor, dir.GetOpposite(), grid))
                    continue;

                if (_exposedNow.Add(neighbor))
                    _flood.Enqueue(neighbor);
            }
        }
    }

    private bool IsExteriorSeed(EntityUid uid, MapGridComponent grid, Vector2i indices)
    {
        foreach (var dir in Cardinals)
        {
            if (_atmos.IsTileAirBlocked(uid, indices, dir, grid))
                continue;

            var neighbor = indices.Offset(dir);
            if (!_floorTiles.Contains(neighbor))
                return true;
        }

        return false;
    }

    private void MakeSealed(EntityUid uid, MapGridComponent grid, GridAtmosphereComponent atmos, TileAtmosphere tile)
    {
        var volume = Atmospherics.CellVolume * grid.TileSize;
        var air = new GasMixture(volume) { Temperature = Atmospherics.T20C };
        if (tile.Air != null)
            _atmos.Merge(air, tile.Air);

        DetachFromMapTiles(atmos, tile);
        tile.Air = air;
        tile.AirArchived = null;
        tile.ArchivedCycle = 0;
        tile.LastShare = 0f;
        tile.Space = false;

        // Re-link adjacency with the rest of the sealed room and wake it up.
        _atmos.InvalidateTile((uid, atmos), tile.GridIndices);
    }

    #endregion

    #region Host coupling

    private void RelinkExposed(
        EntityUid uid,
        SubGridComponent sub,
        MapGridComponent grid,
        TransformComponent xform,
        GridAtmosphereComponent atmos,
        EntityUid mapUid,
        State state)
    {
        if (state.Exposed.Count == 0)
            return;

        CollectCandidates(uid, sub, grid, xform);

        _removeBuffer.Clear();
        foreach (var (indices, link) in state.Exposed)
        {
            if (!atmos.Tiles.TryGetValue(indices, out var tile))
            {
                _removeBuffer.Add(indices);
                continue;
            }

            var target = ResolveTarget(uid, grid, indices, mapUid, link, out var space);
            if (ReferenceEquals(tile.Air, target) && tile.Space == space)
                continue;

            AliasTile(tile, target, space, link);
        }

        foreach (var indices in _removeBuffer)
        {
            state.Exposed.Remove(indices);
        }
    }

    /// <summary>
    /// Every tick: keep exposed tiles out of SubGrid LINDA and forward any local change to the host.
    /// </summary>
    private void IsolateExposed(GridAtmosphereComponent atmos, State state)
    {
        foreach (var (indices, link) in state.Exposed)
        {
            if (!atmos.Tiles.TryGetValue(indices, out var tile))
                continue;

            var touched = tile.Excited;
            if (tile.Air is { } air)
            {
                var moles = air.TotalMoles;
                if (MathF.Abs(moles - link.LastMoles) > ExciteMolesDelta)
                    touched = true;
                link.LastMoles = moles;
            }

            if (touched)
                ExciteHost(link);

            _atmos.SubGridIsolateTile(atmos, tile);
        }
    }

    /// <summary>
    /// Map-shell tiles around the pad (<see cref="TileAtmosphere.NoGridTile"/>) default to the map
    /// atmosphere. Point them at a snapshot of what is actually under them so any stray share
    /// equalises toward the station instead of vacuum.
    /// </summary>
    private void RefreshShells(
        EntityUid uid,
        SubGridComponent sub,
        MapGridComponent grid,
        TransformComponent xform,
        EntityUid mapUid,
        GridAtmosphereComponent atmos)
    {
        CollectCandidates(uid, sub, grid, xform);

        foreach (var tile in atmos.Tiles.Values)
        {
            if (!tile.NoGridTile || !tile.MapAtmosphere)
                continue;

            var target = ResolveTarget(uid, grid, tile.GridIndices, mapUid, null, out var space);
            GasMixture snapshot;
            if (target.Immutable)
            {
                snapshot = target;
            }
            else
            {
                snapshot = target.Clone();
                snapshot.MarkImmutable();
            }

            tile.Air = snapshot;
            tile.AirArchived = null;
            tile.Space = space;
        }
    }

    private void AliasTile(TileAtmosphere tile, GasMixture target, bool space, HostLink link)
    {
        tile.Air = target;
        tile.AirArchived = null;
        tile.ArchivedCycle = 0;
        tile.LastShare = 0f;
        tile.Space = space;
        tile.Hotspot = new Hotspot();
        link.LastMoles = target.TotalMoles;
    }

    private void ExciteHost(HostLink link)
    {
        if (link.HostAtmos != null && link.HostTile != null)
            _atmos.SubGridExciteTile(link.HostAtmos, link.HostTile);
    }

    /// <summary>
    /// Non-SubGrid grids overlapping the pad, current host first.
    /// </summary>
    private void CollectCandidates(EntityUid uid, SubGridComponent sub, MapGridComponent grid, TransformComponent xform)
    {
        _candidates.Clear();
        _gridsBuffer.Clear();

        var worldAabb = _transform.GetWorldMatrix(xform).TransformBox(grid.LocalAABB).Enlarged(1f);
        _mapManager.FindGridsIntersecting(xform.MapID, worldAabb, ref _gridsBuffer);

        foreach (var other in _gridsBuffer)
        {
            if (other.Owner == uid || HasComp<SubGridComponent>(other.Owner))
                continue;

            if (other.Owner == sub.HostGrid)
                _candidates.Insert(0, other);
            else
                _candidates.Add(other);
        }
    }

    /// <summary>
    /// The mixture that a SubGrid tile at <paramref name="indices"/> is physically inside of:
    /// the first host grid with a real tile under it, otherwise the map atmosphere.
    /// </summary>
    private GasMixture ResolveTarget(
        EntityUid uid,
        MapGridComponent grid,
        Vector2i indices,
        EntityUid mapUid,
        HostLink? link,
        out bool space)
    {
        if (link != null)
        {
            link.HostAtmos = null;
            link.HostTile = null;
        }

        var worldPos = _map.GridTileToWorldPos(uid, grid, indices);

        foreach (var (hostUid, hostGrid) in _candidates)
        {
            var hostIndices = _map.WorldToTile(hostUid, hostGrid, worldPos);
            if (!_map.TryGetTileRef(hostUid, hostGrid, hostIndices, out var hostRef) || hostRef.Tile.IsEmpty)
                continue;

            if (!TryComp(hostUid, out GridAtmosphereComponent? hostAtmos))
                break; // Real floor but no atmos on that grid — fall through to map air.

            if (!hostAtmos.Tiles.TryGetValue(hostIndices, out var hostTile))
                break;

            // Tile under a wall has no air of its own — borrow an open neighbour's.
            if (hostTile.Air == null)
            {
                hostTile = null;
                foreach (var dir in Cardinals)
                {
                    if (hostAtmos.Tiles.TryGetValue(hostIndices.Offset(dir), out var adj) &&
                        adj.Air != null && !adj.NoGridTile)
                    {
                        hostTile = adj;
                        break;
                    }
                }

                if (hostTile == null)
                    break;
            }

            if (link != null)
            {
                link.HostAtmos = hostAtmos;
                link.HostTile = hostTile;
            }

            space = hostTile.Space;
            return hostTile.Air!;
        }

        if (TryComp(mapUid, out MapAtmosphereComponent? mapAtmos))
        {
            space = mapAtmos.Space;
            return mapAtmos.Mixture;
        }

        space = true;
        return GasMixture.SpaceGas;
    }

    #endregion

    private static TileAtmosphere GetOrCreateTile(EntityUid gridUid, GridAtmosphereComponent atmos, Vector2i indices)
    {
        if (atmos.Tiles.TryGetValue(indices, out var existing))
            return existing;

        var tile = new TileAtmosphere(gridUid, indices, new GasMixture(Atmospherics.CellVolume));
        atmos.Tiles[indices] = tile;
        return tile;
    }

    /// <summary>
    /// Floor tiles must never sit in <see cref="GridAtmosphereComponent.MapTiles"/>: the engine resets those
    /// to the map default and asserts their air is immutable.
    /// </summary>
    private static void DetachFromMapTiles(GridAtmosphereComponent atmos, TileAtmosphere tile)
    {
        if (!tile.MapAtmosphere)
            return;

        tile.MapAtmosphere = false;
        atmos.MapTiles.Remove(tile);
    }
}
