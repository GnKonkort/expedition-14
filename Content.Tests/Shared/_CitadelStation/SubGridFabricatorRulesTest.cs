using Content.Shared._CitadelStation.SubGrid;
using NUnit.Framework;

namespace Content.Tests.Shared._CitadelStation;

[TestFixture]
[TestOf(typeof(SubGridFabricatorConstants))]
public sealed class SubGridFabricatorRulesTest
{
    private static int I(int x, int y) => SubGridFabricatorConstants.Index(x, y);

    [Test]
    public void StarterTemplateIsValid()
    {
        var report = SubGridFabricatorConstants.Analyze(SubGridFabricatorConstants.StarterTemplate());
        Assert.That(report.Valid, Is.True, report.FirstErrorLocId());
        Assert.That(report.BadCells, Is.Empty);
    }

    [Test]
    public void EmptyIsInvalid()
    {
        var report = SubGridFabricatorConstants.Analyze(new SubGridFabricatorCell[SubGridFabricatorConstants.CellCount]);
        Assert.That(report.Valid, Is.False);
        Assert.That(report.FirstErrorLocId(), Is.EqualTo("subgrid-fab-err-empty"));
    }

    [Test]
    public void DisconnectedIslandIsFlagged()
    {
        var cells = SubGridFabricatorConstants.StarterTemplate();
        cells[I(0, 0)] = SubGridFabricatorCell.Floor;

        var report = SubGridFabricatorConstants.Analyze(cells);
        Assert.That(report.Connected, Is.False);
        Assert.That(report.Valid, Is.False);
        Assert.That(report.BadCells, Does.Contain(I(0, 0)));
    }

    [Test]
    public void InwardStairsAreFlagged()
    {
        var cells = SubGridFabricatorConstants.StarterTemplate();
        // Template stairs sit at (2,7) facing west; turn them east (into the core).
        cells[I(2, 7)] = SubGridFabricatorCell.StairsEast;

        var report = SubGridFabricatorConstants.Analyze(cells);
        Assert.That(report.StairsOk, Is.False);
        Assert.That(report.BadCells, Does.Contain(I(2, 7)));
    }

    [Test]
    public void PickOutwardDirFacesOut()
    {
        var cells = new SubGridFabricatorCell[SubGridFabricatorConstants.CellCount];
        // Horizontal strip y=5, x=1..3; end cell (3,5) only faces out east / north / south.
        cells[I(1, 5)] = SubGridFabricatorCell.Floor;
        cells[I(2, 5)] = SubGridFabricatorCell.Floor;
        cells[I(3, 5)] = SubGridFabricatorCell.Floor;

        var dir = SubGridFabricatorConstants.PickOutwardDir(cells, 3, 5, thruster: false, preferred: null);
        Assert.That(dir, Is.EqualTo(SubGridFabricatorDir.East));

        // Preferred direction kept when valid.
        Assert.That(SubGridFabricatorConstants.PickOutwardDir(cells, 3, 5, false, SubGridFabricatorDir.East),
            Is.EqualTo(SubGridFabricatorDir.East));

        // Middle of the strip has no inward neighbour along N/S, so only... nothing faces out cleanly.
        Assert.That(SubGridFabricatorConstants.PickOutwardDir(cells, 2, 5, false, null), Is.Null);
    }

    [Test]
    public void ThrusterAutoPrefersMissingDirection()
    {
        var cells = SubGridFabricatorConstants.StarterTemplate();
        // Remove the east thruster; an auto thruster on (4,6) (floor, east edge) should pick East
        // even though South/North may also be outward there.
        cells[I(4, 8)] = SubGridFabricatorCell.Floor;
        var dir = SubGridFabricatorConstants.PickOutwardDir(cells, 4, 6, thruster: true, preferred: null);
        Assert.That(dir, Is.EqualTo(SubGridFabricatorDir.East));
    }
}

[TestFixture]
[TestOf(typeof(SubGridFabricatorConstants))]
public sealed class SubGridVehicleTypeRulesTest
{
    private static int I(int x, int y) => SubGridFabricatorConstants.Index(x, y);

    [TestCase(SubGridVehicleType.Car)]
    [TestCase(SubGridVehicleType.Tank)]
    [TestCase(SubGridVehicleType.Fighter)]
    [TestCase(SubGridVehicleType.Hover)]
    public void EachTypeTemplateIsValid(SubGridVehicleType type)
    {
        var report = SubGridFabricatorConstants.Analyze(SubGridFabricatorConstants.StarterTemplate(type), type);
        Assert.That(report.Valid, Is.True, report.FirstErrorLocId());
    }

    [Test]
    public void CarNeedsFourWheelsOnOppositeSides()
    {
        var cells = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.Car);
        // Turn one east wheel back into plain floor -> 3 wheels.
        for (var i = 0; i < cells.Length; i++)
        {
            if (cells[i] == SubGridFabricatorCell.WheelEast)
            {
                cells[i] = SubGridFabricatorCell.Floor;
                break;
            }
        }

        var report = SubGridFabricatorConstants.Analyze(cells, SubGridVehicleType.Car);
        Assert.That(report.WheelsOk, Is.False);
        Assert.That(report.FirstErrorLocId(), Is.EqualTo("subgrid-fab-err-wheels"));
    }

    [Test]
    public void WheelsOnlyOnCars()
    {
        var car = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.Car);
        var report = SubGridFabricatorConstants.Analyze(car, SubGridVehicleType.Tank);
        Assert.That(report.Valid, Is.False);
        Assert.That(report.FirstErrorLocId(), Is.EqualTo("subgrid-fab-err-wheels-not-allowed"));
        Assert.That(report.BadCells, Is.Not.Empty);
    }

    [Test]
    public void GroundVehiclesDontNeedThrustersOrGyro()
    {
        var tank = SubGridFabricatorConstants.StarterTemplate(SubGridVehicleType.Tank);
        var report = SubGridFabricatorConstants.Analyze(tank, SubGridVehicleType.Tank);
        Assert.That(report.Gyros, Is.Zero);
        Assert.That(report.ThrusterTotal, Is.Zero);
        Assert.That(report.Valid, Is.True);

        // The same hull as a fighter is missing gyro + thrusters.
        Assert.That(SubGridFabricatorConstants.Analyze(tank, SubGridVehicleType.Fighter).Valid, Is.False);
    }

    [Test]
    public void WheelAutoDirectionPrefersOppositeSide()
    {
        var cells = new SubGridFabricatorCell[SubGridFabricatorConstants.CellCount];
        // 2-wide block x=2..3, y=5..7 with a west wheel at (2,6).
        for (var x = 2; x <= 3; x++)
        for (var y = 5; y <= 7; y++)
        {
            cells[I(x, y)] = SubGridFabricatorCell.Floor;
        }

        cells[I(2, 6)] = SubGridFabricatorCell.WheelWest;

        // (3,7) could face north or east; east pairs with the west wheel.
        Assert.That(SubGridFabricatorConstants.PickWheelDir(cells, 3, 7, null), Is.EqualTo(SubGridFabricatorDir.East));
    }
}
