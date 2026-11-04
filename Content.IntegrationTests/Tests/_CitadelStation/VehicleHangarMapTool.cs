using System.Collections.Generic;
using System.Linq;
using System.Text;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Utility;
using System.IO;
using System.Numerics;
using Content.Server._CitadelStation.SubGrid.Arc;
using Content.Shared.DeviceLinking;
using Content.Shared._CitadelStation.SubGrid.Arc;
using Robust.Shared.ContentPack;

namespace Content.IntegrationTests.Tests._CitadelStation;

/// <summary>
/// One-off map tooling for the VehicleHangar test map. Explicit: never runs in CI.
/// </summary>
[TestFixture, Explicit]
public sealed class VehicleHangarMapTool
{
    private static readonly ResPath MapPath = new("/Maps/_CitadelStation/Test/vehiclehangar.yml");

    [Test]
    public async Task DumpLayout()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var loader = entMan.System<MapLoaderSystem>();
        var mapSys = entMan.System<SharedMapSystem>();

        await server.WaitPost(() =>
        {
            Assert.That(loader.TryLoadMap(MapPath, out var map, out var grids), Is.True);
            foreach (var grid in grids!)
            {
                TestContext.Out.WriteLine(Render(entMan, mapSys, grid));
            }
        });

        await pair.CleanReturnAsync();
    }

    /// <summary>
    /// Builds the two-station test map: arc hover room + stops + console + call button on the station,
    /// LV cable to the fabricator / room lights / airlock, then a 180° copy of the station facing it across
    /// a short gap, the two pier stops linked (a rope), and writes the result over vehiclehangar.yml.
    /// </summary>
    [Test]
    public async Task BuildTwinHangars()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;
        var loader = entMan.System<MapLoaderSystem>();
        var mapSys = entMan.System<SharedMapSystem>();
        var xformSys = entMan.System<SharedTransformSystem>();
        var links = entMan.System<SharedDeviceLinkSystem>();
        var res = server.ResolveDependency<IResourceManager>();

        var gridTmp = new ResPath("/vehiclehangar_station.yml");
        var mapTmp = new ResPath("/vehiclehangar_out.yml");

        await server.WaitPost(() =>
        {
            Assert.That(loader.TryLoadMap(MapPath, out var map, out var grids), Is.True);
            // Not idempotent: only ever run on the original single-station map.
            if (grids!.Count != 1)
                Assert.Ignore("vehiclehangar.yml already has the twin station; restore the original to rebuild.");
            var station = grids!.Single();
            var gridUid = station.Owner;
            var grid = station.Comp;

            EntityCoordinates At(int x, int y) => new(gridUid, x + 0.5f, y + 0.5f);

            List<EntityUid> OnTile(int x, int y)
            {
                var list = new List<EntityUid>();
                var q = entMan.AllEntityQueryEnumerator<TransformComponent>();
                while (q.MoveNext(out var uid, out var x2))
                {
                    if (x2.ParentUid == gridUid && mapSys.LocalToTile(gridUid, grid, x2.Coordinates) == new Vector2i(x, y))
                        list.Add(uid);
                }

                return list;
            }

            string? Proto(EntityUid uid) => entMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID;

            EntityUid SpawnAnchored(string proto, int x, int y, Angle rot = default)
            {
                var uid = entMan.SpawnEntity(proto, At(x, y));
                xformSys.SetLocalRotation(uid, rot);
                var xf = entMan.GetComponent<TransformComponent>(uid);
                if (!xf.Anchored)
                    xformSys.AnchorEntity(uid, xf);
                return uid;
            }

            // Clear the room footprint of loose things (spawn point, sheets): move them 2 tiles north.
            foreach (var (x, y) in new[] { (-4, -4), (-2, -4), (-3, -4) })
            {
                foreach (var uid in OnTile(x, y))
                {
                    if (Proto(uid) is "SpawnPointLatejoin" or "SheetSteel" or "SheetUranium")
                        xformSys.SetCoordinates(uid, At(x, y + 2));
                }
            }

            // Wall-mounted lights sitting where the new walls go would end up inside them.
            foreach (var (x, y) in new[] { (-1, -8), (-1, -7), (-1, -6), (-1, -5), (-7, -4), (-6, -4), (-5, -4), (-3, -4), (-2, -4), (-1, -4) })
            {
                foreach (var uid in OnTile(x, y))
                {
                    if (Proto(uid) == "Poweredlight")
                        entMan.DeleteEntity(uid);
                }
            }

            // Arc hover room: interior x -7..-2, y -8..-5; walls on y = -4 and x = -1; airlock at (-4,-4).
            for (var x = -7; x <= -1; x++)
            {
                if (x != -4)
                    SpawnAnchored("WallReinforced", x, -4);
            }

            for (var y = -8; y <= -5; y++)
                SpawnAnchored("WallReinforced", -1, y);

            SpawnAnchored("AirlockGlass", -4, -4);

            // Stops: one in the room, one on the south pier tip (the path leaves through the air curtain).
            var roomStop = SpawnAnchored("ArcStop", -5, -6);
            var pierStop = SpawnAnchored("ArcStop", -14, -6);
            Link(links, roomStop, pierStop, ArcNetworkSystem.PathOut, ArcNetworkSystem.PathIn);

            // Console in the room + call button on the room's north wall, facing the hangar.
            var console = SpawnAnchored("ArcStopConsole", -7, -8);
            Link(links, console, roomStop, ArcNetworkSystem.ConsoleOut, ArcNetworkSystem.ConsoleIn);
            var button = SpawnAnchored("ArcCallButton", -6, -4, Angle.FromDegrees(180));
            Link(links, button, roomStop, "Pressed", ArcNetworkSystem.CallPort);

            // LV cable: fabricator, room lights, airlock.
            ConnectLv(entMan, mapSys, gridUid, grid, new Vector2i(-1, -3));
            ConnectLv(entMan, mapSys, gridUid, grid, new Vector2i(-4, -8));
            ConnectLv(entMan, mapSys, gridUid, grid, new Vector2i(-8, -6));
            ConnectLv(entMan, mapSys, gridUid, grid, new Vector2i(-4, -4));

            // Copy the station, rotated 180 degrees, west of it so the hangars face each other.
            Assert.That(loader.TrySaveGrid(gridUid, gridTmp), Is.True);
            var mapId = entMan.GetComponent<MapComponent>(map!.Value).MapId;
            Assert.That(loader.TryLoadGrid(mapId, gridTmp, out var copy, null, new Vector2(-38f, 0f), Angle.FromDegrees(180)), Is.True);
            var metaSys = entMan.System<MetaDataSystem>();
            metaSys.SetEntityName(copy!.Value, "Vehicle Hangar B");
            metaSys.SetEntityName(gridUid, "Vehicle Hangar A");

            EntityUid copyPier = default;
            var stops = entMan.AllEntityQueryEnumerator<ArcStopComponent, TransformComponent>();
            while (stops.MoveNext(out var uid, out _, out var xf))
            {
                if (xf.ParentUid == copy.Value.Owner &&
                    mapSys.LocalToTile(copy.Value.Owner, copy.Value.Comp, xf.Coordinates) == new Vector2i(-14, -6))
                    copyPier = uid;
            }

            Assert.That(copyPier, Is.Not.EqualTo(EntityUid.Invalid), "Copied pier stop not found.");
            Link(links, pierStop, copyPier, ArcNetworkSystem.PathOut, ArcNetworkSystem.PathIn);

            Assert.That(loader.TrySaveMap(map.Value.Owner, mapTmp), Is.True);
        });

        string text;
        using (var reader = res.UserData.OpenText(mapTmp))
            text = reader.ReadToEnd();

        var repoMap = Path.Combine(FindRepoRoot(), "Resources", "Maps", "_CitadelStation", "Test", "vehiclehangar.yml");
        File.WriteAllText(repoMap, text);
        TestContext.Out.WriteLine($"Wrote {repoMap} ({text.Length} chars)");

        await pair.CleanReturnAsync();
    }

    private static void Link(SharedDeviceLinkSystem links, EntityUid source, EntityUid sink, string sourcePort, string sinkPort)
    {
        links.SaveLinks(null, source, sink, new List<(string, string)> { (sourcePort, sinkPort) });
    }

    /// <summary>Lay LV cable (CableApcExtension) from <paramref name="from"/> to the nearest existing LV cable.</summary>
    private static void ConnectLv(IEntityManager entMan, SharedMapSystem mapSys, EntityUid gridUid, MapGridComponent grid, Vector2i from)
    {
        var lv = new HashSet<Vector2i>();
        var q = entMan.AllEntityQueryEnumerator<TransformComponent, MetaDataComponent>();
        while (q.MoveNext(out _, out var xf, out var meta))
        {
            if (xf.ParentUid == gridUid && meta.EntityPrototype?.ID == "CableApcExtension")
                lv.Add(mapSys.LocalToTile(gridUid, grid, xf.Coordinates));
        }

        if (lv.Contains(from))
            return;

        var prev = new Dictionary<Vector2i, Vector2i> { [from] = from };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(from);
        Vector2i? hit = null;
        var offsets = new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) };
        while (queue.TryDequeue(out var cur))
        {
            if (lv.Contains(cur))
            {
                hit = cur;
                break;
            }

            foreach (var off in offsets)
            {
                var next = cur + off;
                if (prev.ContainsKey(next) || !mapSys.TryGetTileRef(gridUid, grid, next, out var t) || t.Tile.IsEmpty)
                    continue;
                prev[next] = cur;
                queue.Enqueue(next);
            }
        }

        Assert.That(hit, Is.Not.Null, $"No LV cable reachable from {from}");
        var node = prev[hit!.Value];
        while (true)
        {
            entMan.SpawnEntity("CableApcExtension", new EntityCoordinates(gridUid, node.X + 0.5f, node.Y + 0.5f));
            if (node == from)
                break;
            node = prev[node];
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SpaceStation14.sln")))
            dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Repo root not found");
        return dir!.FullName;
    }

    public static string Render(IEntityManager entMan, SharedMapSystem mapSys, Entity<MapGridComponent> grid)
    {
        var sb = new StringBuilder();
        var xform = entMan.GetComponent<TransformComponent>(grid);
        sb.AppendLine($"GRID {grid.Owner} pos={xform.LocalPosition} rot={xform.LocalRotation} aabb={grid.Comp.LocalAABB}");

        var tiles = new Dictionary<Vector2i, char>();
        foreach (var t in mapSys.GetAllTiles(grid.Owner, grid.Comp))
        {
            tiles[t.GridIndices] = t.Tile.TypeId == 0 ? '.' : ',';
        }

        var marks = new Dictionary<Vector2i, string>();
        var counts = new Dictionary<string, int>();
        var q = entMan.AllEntityQueryEnumerator<TransformComponent, MetaDataComponent>();
        while (q.MoveNext(out var uid, out var x, out var meta))
        {
            if (x.ParentUid != grid.Owner || meta.EntityPrototype == null)
                continue;

            var id = meta.EntityPrototype.ID;
            counts[id] = counts.GetValueOrDefault(id) + 1;
            var idx = mapSys.LocalToTile(grid.Owner, grid.Comp, x.Coordinates);
            var c = id switch
            {
                "WallReinforced" => "#",
                "APCBasic" => "A",
                "SubstationBasic" => "S",
                "GeneratorRTG" => "G",
                "SubGridPad" => "P",
                "Poweredlight" => "l",
                "ComputerShuttle" => "C",
                "GravityGeneratorMini" => "g",
                "Gyroscope" => "y",
                "SpawnPointLatejoin" => "@",
                "AtmosDeviceFanTiny" => "f",
                _ when id.Contains("Thruster") => "T",
                _ when id.Contains("Airlock") || id.Contains("Door") => "D",
                _ => null!,
            };

            if (c == null)
                continue;
            if (!marks.TryGetValue(idx, out var existing) || existing == "l" || existing == "f")
                marks[idx] = c;
        }

        // Cables by layer, separately.
        var cables = new Dictionary<string, HashSet<Vector2i>>
        {
            ["CableHV"] = new(), ["CableMV"] = new(), ["CableApcExtension"] = new(),
        };
        var q2 = entMan.AllEntityQueryEnumerator<TransformComponent, MetaDataComponent>();
        while (q2.MoveNext(out var uid, out var x, out var meta))
        {
            if (x.ParentUid != grid.Owner || meta.EntityPrototype == null)
                continue;
            if (cables.TryGetValue(meta.EntityPrototype.ID, out var set))
                set.Add(mapSys.LocalToTile(grid.Owner, grid.Comp, x.Coordinates));
        }

        var minX = tiles.Keys.Min(k => k.X);
        var maxX = tiles.Keys.Max(k => k.X);
        var minY = tiles.Keys.Min(k => k.Y);
        var maxY = tiles.Keys.Max(k => k.Y);

        void Layer(string title, System.Func<Vector2i, char> cell)
        {
            sb.AppendLine($"--- {title} (x {minX}..{maxX}, y {maxY}..{minY})");
            for (var y = maxY; y >= minY; y--)
            {
                sb.Append($"{y,4} ");
                for (var x = minX; x <= maxX; x++)
                {
                    sb.Append(cell(new Vector2i(x, y)));
                }
                sb.AppendLine();
            }
        }

        Layer("objects", p => marks.TryGetValue(p, out var m) ? m[0] : tiles.GetValueOrDefault(p, ' '));
        foreach (var (name, set) in cables)
        {
            Layer(name, p => set.Contains(p) ? '+' : tiles.ContainsKey(p) ? '.' : ' ');
        }

        sb.AppendLine("--- key entities");
        var q3 = entMan.AllEntityQueryEnumerator<TransformComponent, MetaDataComponent>();
        while (q3.MoveNext(out var uid, out var x, out var meta))
        {
            if (x.ParentUid != grid.Owner || meta.EntityPrototype == null)
                continue;
            var id = meta.EntityPrototype.ID;
            if (id is "WallReinforced" or "CableApcExtension" or "CableHV" or "CableMV" or "AtmosDeviceFanTiny" || id.Contains("Thruster"))
                continue;
            sb.AppendLine($"{id} tile={mapSys.LocalToTile(grid.Owner, grid.Comp, x.Coordinates)} local={x.LocalPosition} rot={x.LocalRotation.Degrees:F0} anchored={x.Anchored}");
        }

        sb.AppendLine("--- counts");
        foreach (var (id, n) in counts.OrderBy(k => k.Key))
        {
            sb.AppendLine($"{id}: {n}");
        }

        return sb.ToString();
    }
}
