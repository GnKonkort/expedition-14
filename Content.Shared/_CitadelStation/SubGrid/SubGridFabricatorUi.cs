using System.Linq;
using Robust.Shared.Serialization;

namespace Content.Shared._CitadelStation.SubGrid;

/// <summary>Cell types for the SubGrid fabricator blueprint canvas.</summary>
[Serializable, NetSerializable]
public enum SubGridFabricatorCell : byte
{
    Empty = 0,
    Floor = 1,
    StairsNorth = 2,
    StairsEast = 3,
    StairsSouth = 4,
    StairsWest = 5,
    Core = 6,
    Console = 7,
    ThrusterNorth = 8,
    ThrusterEast = 9,
    ThrusterSouth = 10,
    ThrusterWest = 11,
    Gyroscope = 12,
    // Wheels: a floor tile with a wheel hanging off the given outer side.
    WheelNorth = 13,
    WheelEast = 14,
    WheelSouth = 15,
    WheelWest = 16,
}

/// <summary>What kind of vehicle the fabricator builds. Decides parts, rules and handling.</summary>
[Serializable, NetSerializable]
public enum SubGridVehicleType : byte
{
    /// <summary>Thruster craft. Fast in open space, bleeds speed over another grid; big ones are slow.</summary>
    Fighter = 0,
    /// <summary>Drives on wheels over a grid. Space thrusters (optional) let it fly in open space.</summary>
    Car = 1,
    /// <summary>Drives on tracks (drawn automatically on its sides). Thrusters optional for flight.</summary>
    Tank = 2,
    /// <summary>Hover tank: thruster driven, heavy damping, rotation locked.</summary>
    Hover = 3,
    /// <summary>
    /// Arc hover platform: rides an arc-stop path like a train. Built from a stop console; only steps,
    /// a core and (optionally) a console. No thrusters, wheels or gyroscopes.
    /// </summary>
    ArcHover = 4,
}

/// <summary>Cardinal used by directional pieces (stairs / thrusters). Index order matches <see cref="SubGridFabricatorConstants.Offsets"/>.</summary>
public enum SubGridFabricatorDir : byte
{
    North = 0,
    East = 1,
    South = 2,
    West = 3,
}

[Serializable, NetSerializable]
public enum SubGridFabricatorUiKey : byte
{
    Key,
}

/// <summary>Everything the UI needs to explain why a blueprint is (not) buildable.</summary>
public sealed class SubGridFabricatorReport
{
    public int Tiles;
    public int Cores;
    public int Consoles;
    public int Gyros;
    public int Stairs;
    public int BadStairs;
    /// <summary>Thruster count per outward direction, indexed by <see cref="SubGridFabricatorDir"/>.</summary>
    public readonly int[] Thrusters = new int[4];
    public int BadThrusters;
    /// <summary>Total thrusters, including ones off the edge.</summary>
    public int ThrusterTotal;
    /// <summary>Wheel count per outward side, indexed by <see cref="SubGridFabricatorDir"/>.</summary>
    public readonly int[] Wheels = new int[4];
    public int BadWheels;
    public bool Connected = true;
    public SubGridVehicleType Type;

    /// <summary>Indices of cells that break a rule (wrongly facing pieces, disconnected islands).</summary>
    public readonly HashSet<int> BadCells = new();

    public bool HasTiles => Tiles > 0;
    public bool CoreOk => Cores == 1;
    public bool ConsoleOk => IsArc ? Consoles <= 1 : Consoles == 1;
    public bool StairsOk => Stairs >= 1 && BadStairs == 0;
    public bool ThrusterEdgesOk => BadThrusters == 0;
    public int WheelTotal => Wheels[0] + Wheels[1] + Wheels[2] + Wheels[3];

    /// <summary>Thruster craft (fighter / hover) need yaw and full four-way thrust; ground vehicles don't.</summary>
    public bool ThrusterCraft => Type is SubGridVehicleType.Fighter or SubGridVehicleType.Hover;
    public bool IsArc => Type == SubGridVehicleType.ArcHover;
    /// <summary>Arc platforms carry no propulsion parts at all.</summary>
    public bool PropulsionOk => !IsArc || ThrusterTotal == 0 && Gyros == 0;
    public bool GyroRequired => ThrusterCraft;
    public bool GyroOk => !GyroRequired || Gyros >= 1;
    public bool ThrusterDirsRequired => ThrusterCraft;
    public bool ThrusterDirsOk => !ThrusterDirsRequired ||
                                  Thrusters[0] > 0 && Thrusters[1] > 0 && Thrusters[2] > 0 && Thrusters[3] > 0;

    public bool WheelsAllowed => Type == SubGridVehicleType.Car;
    /// <summary>Cars: at least MinWheels wheels, with wheels on an opposite pair of sides.</summary>
    public bool WheelsOk => WheelsAllowed
        ? BadWheels == 0 && WheelTotal >= SubGridFabricatorConstants.MinWheels &&
          (Wheels[0] > 0 && Wheels[2] > 0 || Wheels[1] > 0 && Wheels[3] > 0)
        : WheelTotal == 0 && BadWheels == 0;

    public bool Valid => HasTiles && Connected && CoreOk && ConsoleOk && GyroOk && StairsOk && ThrusterDirsOk &&
                         ThrusterEdgesOk && WheelsOk && PropulsionOk;

    /// <summary>First failing rule as a locale id, or null when valid.</summary>
    public string? FirstErrorLocId()
    {
        if (!HasTiles)
            return "subgrid-fab-err-empty";
        if (!Connected)
            return "subgrid-fab-err-connected";
        if (!CoreOk)
            return "subgrid-fab-err-core";
        if (!ConsoleOk)
            return IsArc ? "subgrid-fab-err-arc-console" : "subgrid-fab-err-console";
        if (!GyroOk)
            return "subgrid-fab-err-gyro";
        if (Stairs < 1)
            return "subgrid-fab-err-stairs";
        if (BadStairs > 0)
            return "subgrid-fab-err-stairs-inward";
        if (!ThrusterDirsOk)
            return "subgrid-fab-err-thrusters-cardinal";
        if (!ThrusterEdgesOk)
            return "subgrid-fab-err-thrusters-edge";
        if (!WheelsOk)
            return WheelsAllowed ? "subgrid-fab-err-wheels" : "subgrid-fab-err-wheels-not-allowed";
        if (!PropulsionOk)
            return "subgrid-fab-err-arc-parts";
        return null;
    }
}

public static class SubGridFabricatorConstants
{
    public const int Width = 7;
    public const int Height = 15;
    public const int CellCount = Width * Height;
    public const int MinWheels = 4;

    /// <summary>Unit offsets per <see cref="SubGridFabricatorDir"/> (canvas Y grows north).</summary>
    public static readonly (int Dx, int Dy)[] Offsets = { (0, 1), (1, 0), (0, -1), (-1, 0) };

    public static int Index(int x, int y) => x + y * Width;

    public static bool InBounds(int x, int y) =>
        x >= 0 && x < Width && y >= 0 && y < Height;

    public static bool IsOccupied(SubGridFabricatorCell cell) =>
        cell != SubGridFabricatorCell.Empty;

    public static bool IsStairs(SubGridFabricatorCell cell) =>
        cell is SubGridFabricatorCell.StairsNorth
            or SubGridFabricatorCell.StairsEast
            or SubGridFabricatorCell.StairsSouth
            or SubGridFabricatorCell.StairsWest;

    public static bool IsThruster(SubGridFabricatorCell cell) =>
        cell is SubGridFabricatorCell.ThrusterNorth
            or SubGridFabricatorCell.ThrusterEast
            or SubGridFabricatorCell.ThrusterSouth
            or SubGridFabricatorCell.ThrusterWest;

    public static bool IsWheel(SubGridFabricatorCell cell) =>
        cell is SubGridFabricatorCell.WheelNorth
            or SubGridFabricatorCell.WheelEast
            or SubGridFabricatorCell.WheelSouth
            or SubGridFabricatorCell.WheelWest;

    public static bool IsDirectional(SubGridFabricatorCell cell) => IsStairs(cell) || IsThruster(cell) || IsWheel(cell);

    public static SubGridFabricatorDir? GetDir(SubGridFabricatorCell cell) => cell switch
    {
        SubGridFabricatorCell.StairsNorth or SubGridFabricatorCell.ThrusterNorth or SubGridFabricatorCell.WheelNorth
            => SubGridFabricatorDir.North,
        SubGridFabricatorCell.StairsEast or SubGridFabricatorCell.ThrusterEast or SubGridFabricatorCell.WheelEast
            => SubGridFabricatorDir.East,
        SubGridFabricatorCell.StairsSouth or SubGridFabricatorCell.ThrusterSouth or SubGridFabricatorCell.WheelSouth
            => SubGridFabricatorDir.South,
        SubGridFabricatorCell.StairsWest or SubGridFabricatorCell.ThrusterWest or SubGridFabricatorCell.WheelWest
            => SubGridFabricatorDir.West,
        _ => null,
    };

    public static SubGridFabricatorCell Wheel(SubGridFabricatorDir dir) => dir switch
    {
        SubGridFabricatorDir.North => SubGridFabricatorCell.WheelNorth,
        SubGridFabricatorDir.East => SubGridFabricatorCell.WheelEast,
        SubGridFabricatorDir.South => SubGridFabricatorCell.WheelSouth,
        _ => SubGridFabricatorCell.WheelWest,
    };

    public static SubGridFabricatorCell Stairs(SubGridFabricatorDir dir) => dir switch
    {
        SubGridFabricatorDir.North => SubGridFabricatorCell.StairsNorth,
        SubGridFabricatorDir.East => SubGridFabricatorCell.StairsEast,
        SubGridFabricatorDir.South => SubGridFabricatorCell.StairsSouth,
        _ => SubGridFabricatorCell.StairsWest,
    };

    public static SubGridFabricatorCell Thruster(SubGridFabricatorDir dir) => dir switch
    {
        SubGridFabricatorDir.North => SubGridFabricatorCell.ThrusterNorth,
        SubGridFabricatorDir.East => SubGridFabricatorCell.ThrusterEast,
        SubGridFabricatorDir.South => SubGridFabricatorCell.ThrusterSouth,
        _ => SubGridFabricatorCell.ThrusterWest,
    };

    /// <summary>Outward cardinal offset for stairs / thrusters.</summary>
    public static (int Dx, int Dy) OutwardOffset(SubGridFabricatorCell cell) =>
        GetDir(cell) is { } dir ? Offsets[(int) dir] : (0, 0);

    private static bool OccupiedAt(SubGridFabricatorCell[] cells, int x, int y) =>
        InBounds(x, y) && IsOccupied(cells[Index(x, y)]);

    /// <summary>
    /// Edge-mounted piece facing <paramref name="dir"/>: outward neighbour empty/off-canvas, inward neighbour occupied.
    /// </summary>
    public static bool IsOutwardEdge(SubGridFabricatorCell[] cells, int x, int y, SubGridFabricatorDir dir)
    {
        var (dx, dy) = Offsets[(int) dir];
        return !OccupiedAt(cells, x + dx, y + dy) && OccupiedAt(cells, x - dx, y - dy);
    }

    public static bool IsOutwardEdgeMount(SubGridFabricatorCell[] cells, int x, int y, SubGridFabricatorCell cell) =>
        GetDir(cell) is { } dir && IsOutwardEdge(cells, x, y, dir);

    /// <summary>
    /// Picks an outward-facing direction for a stair / thruster at (x, y).
    /// Keeps <paramref name="preferred"/> when it is valid; thrusters otherwise favour the least-covered
    /// direction so the four cardinals fill up naturally. Null if no edge faces out here.
    /// </summary>
    public static SubGridFabricatorDir? PickOutwardDir(
        SubGridFabricatorCell[] cells,
        int x,
        int y,
        bool thruster,
        SubGridFabricatorDir? preferred)
    {
        if (preferred is { } p && IsOutwardEdge(cells, x, y, p))
            return p;

        int[]? counts = null;
        if (thruster)
        {
            counts = new int[4];
            for (var i = 0; i < cells.Length; i++)
            {
                if (i == Index(x, y))
                    continue;
                if (IsThruster(cells[i]) && GetDir(cells[i]) is { } d)
                    counts[(int) d]++;
            }
        }

        return PickBalanced(cells, x, y, counts);
    }

    /// <summary>Wheels: like thrusters, fill the least-covered side first so both sides get wheels.</summary>
    public static SubGridFabricatorDir? PickWheelDir(SubGridFabricatorCell[] cells, int x, int y, SubGridFabricatorDir? preferred)
    {
        if (preferred is { } p && IsOutwardEdge(cells, x, y, p))
            return p;

        var counts = new int[4];
        for (var i = 0; i < cells.Length; i++)
        {
            if (i != Index(x, y) && IsWheel(cells[i]) && GetDir(cells[i]) is { } d)
                counts[(int) d]++;
        }

        // Prefer the side opposite existing wheels, so an axle pair forms on its own.
        var scores = new int[4];
        for (var i = 0; i < 4; i++)
        {
            scores[i] = counts[i] - counts[(i + 2) % 4];
        }

        return PickBalanced(cells, x, y, scores);
    }

    private static SubGridFabricatorDir? PickBalanced(SubGridFabricatorCell[] cells, int x, int y, int[]? counts)
    {

        SubGridFabricatorDir? best = null;
        var bestScore = int.MaxValue;
        for (var i = 0; i < 4; i++)
        {
            var dir = (SubGridFabricatorDir) i;
            if (!IsOutwardEdge(cells, x, y, dir))
                continue;

            var score = counts?[i] ?? 0;
            if (score >= bestScore)
                continue;

            best = dir;
            bestScore = score;
        }

        return best;
    }

    /// <summary>Full rule check used by the window (checklist + red cells) and the server.</summary>
    public static SubGridFabricatorReport Analyze(SubGridFabricatorCell[] cells,
        SubGridVehicleType type = SubGridVehicleType.Hover)
    {
        var report = new SubGridFabricatorReport { Type = type };
        if (cells.Length != CellCount)
            return report;

        var first = -1;
        for (var x = 0; x < Width; x++)
        {
            for (var y = 0; y < Height; y++)
            {
                var idx = Index(x, y);
                var cell = cells[idx];
                if (!IsOccupied(cell))
                    continue;

                report.Tiles++;
                if (first < 0)
                    first = idx;

                switch (cell)
                {
                    case SubGridFabricatorCell.Core:
                        report.Cores++;
                        break;
                    case SubGridFabricatorCell.Console:
                        report.Consoles++;
                        break;
                    case SubGridFabricatorCell.Gyroscope:
                        report.Gyros++;
                        break;
                }

                if (IsStairs(cell))
                {
                    report.Stairs++;
                    if (!IsOutwardEdgeMount(cells, x, y, cell))
                    {
                        report.BadStairs++;
                        report.BadCells.Add(idx);
                    }
                }
                else if (IsWheel(cell))
                {
                    if (report.WheelsAllowed && IsOutwardEdgeMount(cells, x, y, cell))
                    {
                        report.Wheels[(int) GetDir(cell)!.Value]++;
                    }
                    else
                    {
                        report.BadWheels++;
                        report.BadCells.Add(idx);
                    }
                }
                else if (IsThruster(cell))
                {
                    report.ThrusterTotal++;
                    if (IsOutwardEdgeMount(cells, x, y, cell))
                    {
                        report.Thrusters[(int) GetDir(cell)!.Value]++;
                    }
                    else
                    {
                        report.BadThrusters++;
                        report.BadCells.Add(idx);
                    }
                }
            }
        }

        // Extra cores / consoles are flagged too.
        if (report.Cores > 1 || report.Consoles > 1)
        {
            for (var i = 0; i < cells.Length; i++)
            {
                if (report.Cores > 1 && cells[i] == SubGridFabricatorCell.Core ||
                    report.Consoles > 1 && cells[i] == SubGridFabricatorCell.Console)
                    report.BadCells.Add(i);
            }
        }

        // One piece only: the grid would split into several vehicles otherwise.
        // The largest piece counts as "the vehicle"; every smaller island is flagged.
        if (first >= 0)
        {
            var component = new int[cells.Length];
            Array.Fill(component, -1);
            var sizes = new List<int>();
            var queue = new Queue<int>();

            for (var start = 0; start < cells.Length; start++)
            {
                if (!IsOccupied(cells[start]) || component[start] >= 0)
                    continue;

                var id = sizes.Count;
                var size = 0;
                component[start] = id;
                queue.Enqueue(start);
                while (queue.TryDequeue(out var cur))
                {
                    size++;
                    var cx = cur % Width;
                    var cy = cur / Width;
                    foreach (var (dx, dy) in Offsets)
                    {
                        var nx = cx + dx;
                        var ny = cy + dy;
                        if (!OccupiedAt(cells, nx, ny))
                            continue;
                        var n = Index(nx, ny);
                        if (component[n] >= 0)
                            continue;
                        component[n] = id;
                        queue.Enqueue(n);
                    }
                }

                sizes.Add(size);
            }

            if (sizes.Count > 1)
            {
                report.Connected = false;
                var main = sizes.IndexOf(sizes.Max());
                for (var i = 0; i < cells.Length; i++)
                {
                    if (component[i] >= 0 && component[i] != main)
                        report.BadCells.Add(i);
                }
            }
        }

        return report;
    }

    /// <summary>Shared blueprint rules for client preview and server assemble.</summary>
    public static bool TryValidate(SubGridFabricatorCell[] cells, SubGridVehicleType type, out string errorLocId)
    {
        errorLocId = Analyze(cells, type).FirstErrorLocId() ?? string.Empty;
        return errorLocId.Length == 0;
    }

    /// <summary>A small valid starter design for each vehicle type, centred on the canvas.</summary>
    public static SubGridFabricatorCell[] StarterTemplate(SubGridVehicleType type = SubGridVehicleType.Hover)
    {
        const SubGridFabricatorCell F = SubGridFabricatorCell.Floor;
        const SubGridFabricatorCell Co = SubGridFabricatorCell.Core;
        const SubGridFabricatorCell Cn = SubGridFabricatorCell.Console;
        const SubGridFabricatorCell G = SubGridFabricatorCell.Gyroscope;

        // Rows listed north -> south, columns west -> east.
        var rows = type switch
        {
            SubGridVehicleType.Fighter => new[,]
            {
                { F, SubGridFabricatorCell.ThrusterNorth, F },
                { SubGridFabricatorCell.ThrusterWest, Cn, SubGridFabricatorCell.ThrusterEast },
                { SubGridFabricatorCell.StairsWest, Co, G },
                { F, SubGridFabricatorCell.ThrusterSouth, F },
            },
            SubGridVehicleType.Car => new[,]
            {
                { F, Cn, F },
                { SubGridFabricatorCell.WheelWest, F, SubGridFabricatorCell.WheelEast },
                { SubGridFabricatorCell.StairsWest, Co, F },
                { SubGridFabricatorCell.WheelWest, F, SubGridFabricatorCell.WheelEast },
                { F, F, F },
            },
            SubGridVehicleType.ArcHover => new[,]
            {
                { F, Cn, F },
                { F, Co, F },
                { SubGridFabricatorCell.StairsWest, F, SubGridFabricatorCell.StairsEast },
                { F, F, F },
            },
            SubGridVehicleType.Tank => new[,]
            {
                { F, Cn, F },
                { F, Co, F },
                { F, F, F },
                { F, F, F },
                { F, SubGridFabricatorCell.StairsSouth, F },
            },
            _ => new[,]
            {
                { F, SubGridFabricatorCell.ThrusterNorth, F },
                { SubGridFabricatorCell.ThrusterWest, Cn, SubGridFabricatorCell.ThrusterEast },
                { SubGridFabricatorCell.StairsWest, Co, F },
                { F, G, F },
                { F, SubGridFabricatorCell.ThrusterSouth, F },
            },
        };

        var cells = new SubGridFabricatorCell[CellCount];
        var h = rows.GetLength(0);
        var w = rows.GetLength(1);
        var x0 = (Width - w) / 2;
        var yTop = (Height + h) / 2 - 1;
        for (var r = 0; r < h; r++)
        {
            for (var c = 0; c < w; c++)
            {
                cells[Index(x0 + c, yTop - r)] = rows[r, c];
            }
        }

        return cells;
    }
}

/// <summary>Fabricator UI state: the stored blueprint (shared by everyone using this machine) + materials.</summary>
[Serializable, NetSerializable]
public sealed class SubGridFabricatorBoundUserInterfaceState : BoundUserInterfaceState
{
    public SubGridFabricatorCell[] Cells;
    public SubGridVehicleType Type;
    public int SteelAvailable;
    public int UraniumAvailable;
    public int SteelRequired;
    public int UraniumRequired;

    public SubGridFabricatorBoundUserInterfaceState(
        SubGridFabricatorCell[] cells,
        SubGridVehicleType type,
        int steelAvailable,
        int uraniumAvailable,
        int steelRequired,
        int uraniumRequired)
    {
        Cells = cells;
        Type = type;
        SteelAvailable = steelAvailable;
        UraniumAvailable = uraniumAvailable;
        SteelRequired = steelRequired;
        UraniumRequired = uraniumRequired;
    }
}

/// <summary>Client edited the blueprint; server stores it so it survives closing the window.</summary>
[Serializable, NetSerializable]
public sealed class SubGridFabricatorSetBlueprintMessage : BoundUserInterfaceMessage
{
    public readonly SubGridFabricatorCell[] Cells;
    public readonly SubGridVehicleType Type;

    public SubGridFabricatorSetBlueprintMessage(SubGridFabricatorCell[] cells, SubGridVehicleType type)
    {
        Cells = cells;
        Type = type;
    }
}

[Serializable, NetSerializable]
public sealed class SubGridFabricatorAssembleMessage : BoundUserInterfaceMessage
{
    public readonly SubGridFabricatorCell[] Cells;
    public readonly SubGridVehicleType Type;

    public SubGridFabricatorAssembleMessage(SubGridFabricatorCell[] cells, SubGridVehicleType type)
    {
        Cells = cells;
        Type = type;
    }
}

[Serializable, NetSerializable]
public sealed class SubGridFabricatorClearMessage : BoundUserInterfaceMessage;
