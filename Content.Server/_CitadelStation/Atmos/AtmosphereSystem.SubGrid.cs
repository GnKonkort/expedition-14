using Content.Server.Atmos.Components;
using Content.Shared.Atmos;

// CitadelStation: SubGrid atmos coupling hooks.
// Kept in a partial so SubGridAtmosSystem can detach / excite LINDA tiles without
// widening access on the private processing internals.
namespace Content.Server.Atmos.EntitySystems;

public sealed partial class AtmosphereSystem
{
    /// <summary>
    /// Removes a tile from LINDA on its grid: deactivates it, drops its excited group and
    /// cuts adjacency in both directions so neighbours never share with it.
    /// The tile keeps whatever <see cref="TileAtmosphere.Air"/> it has, so reads/writes
    /// through the API still work — they just don't get simulated on this grid.
    /// </summary>
    public void SubGridIsolateTile(GridAtmosphereComponent atmos, TileAtmosphere tile)
    {
        RemoveActiveTile(atmos, tile);
        atmos.HighPressureDelta.Remove(tile);
        // Hotspots are left alone on purpose: a fire on an open pad tile burns the shared (host) air.
        atmos.SuperconductivityTiles.Remove(tile);
        tile.PressureDifference = 0f;

        for (var i = 0; i < Atmospherics.Directions; i++)
        {
            if (tile.AdjacentTiles[i] is { } adj)
            {
                var opposite = i.ToOppositeIndex();
                adj.AdjacentTiles[opposite] = null;
                adj.AdjacentBits &= ~(AtmosDirection) (1 << opposite);
                if (!adj.AdjacentBits.IsFlagSet(adj.MonstermosInfo.CurrentTransferDirection))
                    adj.MonstermosInfo.CurrentTransferDirection = AtmosDirection.Invalid;
            }

            tile.AdjacentTiles[i] = null;
        }

        tile.AdjacentBits = AtmosDirection.Invalid;
        tile.MonstermosInfo.CurrentTransferDirection = AtmosDirection.Invalid;
    }

    /// <summary>Marks a tile active so LINDA processes it next cycle.</summary>
    public void SubGridExciteTile(GridAtmosphereComponent atmos, TileAtmosphere tile)
    {
        AddActiveTile(atmos, tile);
    }
}
