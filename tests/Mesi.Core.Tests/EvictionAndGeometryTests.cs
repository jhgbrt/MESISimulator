using MESI_Simulator;
using NUnit.Framework;

namespace Mesi.Core.Tests;

[TestFixture]
public class EvictionAndGeometryTests
{
    // With 16 lines of 16 bytes, addresses 0x0A0 and 0x1A0 map to the same slot (index 10).
    private static readonly MemoryAddress First = 0x0A0;
    private static readonly MemoryAddress Conflicting = 0x1A0;

    [Test]
    public void Geometry_SplitsAddresses()
    {
        var g = new CacheGeometry(16, 16);

        Assert.That(g.Align(0xABC3F), Is.EqualTo(new AlignedAddress(0xABC30)));
        Assert.That(g.OffsetOf(0xABC3F), Is.EqualTo(0xF));
        Assert.That(g.IndexOf(g.Align(0xABC3F)), Is.EqualTo(3));
        Assert.That(g.IndexOf(g.Align(First)), Is.EqualTo(g.IndexOf(g.Align(Conflicting))));
    }

    [Test]
    public void Geometry_UsesConfiguredSizes()
    {
        var g = new CacheGeometry(lineSize: 64, numberOfLines: 4);

        Assert.That(g.Align(0x1FF), Is.EqualTo(new AlignedAddress(0x1C0)));
        Assert.That(g.OffsetOf(0x1FF), Is.EqualTo(0x3F));
        Assert.That(g.IndexOf(new AlignedAddress(0x1C0)), Is.EqualTo(3));
        Assert.That(g.IndexOf(new AlignedAddress(0x200)), Is.EqualTo(0));
    }

    [TestCase(0, 16)]
    [TestCase(12, 16)]
    [TestCase(16, 0)]
    [TestCase(16, 12)]
    public void Geometry_RejectsNonPowersOfTwo(int lineSize, int lines) =>
        Assert.That(() => new CacheGeometry(lineSize, lines), Throws.TypeOf<ArgumentOutOfRangeException>());

    [Test]
    public void EvictingModifiedLine_WritesItBack()
    {
        var sim = new Simulator();
        sim.Write(0, First, 99);

        var bus = sim.BusTraffic(() => sim.Read(0, Conflicting));

        Assert.That(bus.Select(t => t.Operation), Is.EqualTo(new[] { BusOperation.Flush, BusOperation.BusRd }));
        Assert.That(bus[0].Line, Is.EqualTo(new AlignedAddress(First.Value)));
        Assert.That(sim.Memory.PeekInt32(First), Is.EqualTo(99));
        Assert.That(sim.State(0, First), Is.EqualTo(MesiState.Invalid));
        Assert.That(sim.State(0, Conflicting), Is.EqualTo(MesiState.Exclusive));
        Assert.That(sim.ReadValue(1, First), Is.EqualTo(99));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EvictingCleanLine_IsSilent(bool shared)
    {
        var sim = new Simulator();
        sim.Read(0, First);
        if (shared) sim.Read(1, First);

        var bus = sim.BusTraffic(() => sim.Read(0, Conflicting));

        Assert.That(bus.Select(t => t.Operation), Is.EqualTo(new[] { BusOperation.BusRd }));
        Assert.That(sim.State(0, First), Is.EqualTo(MesiState.Invalid));
    }

    [Test]
    public void Snooping_DoesNotEvictTheLocalLine()
    {
        var sim = new Simulator();
        sim.Write(0, First, 5);

        sim.Read(1, Conflicting);
        sim.Write(1, Conflicting, 6);

        Assert.That(sim.State(0, First), Is.EqualTo(MesiState.Modified));
        Assert.That(sim.ReadValue(0, First), Is.EqualTo(5));
    }

    [Test]
    public void LastStateOfALineThatWasOnlyEvicted_IsPreservedInMemory()
    {
        var sim = new Simulator();
        sim.Write(0, First, 1);
        sim.Write(0, Conflicting, 2);
        sim.Write(0, First, 3);

        Assert.That(sim.ReadValue(1, Conflicting), Is.EqualTo(2));
        Assert.That(sim.ReadValue(1, First), Is.EqualTo(3));
    }

    [Test]
    public void AccessCrossingALineBoundary_IsSplitOverTwoLines()
    {
        var sim = new Simulator();
        MemoryAddress straddling = 0x4E; // bytes 0x4E..0x51: two in line 0x40, two in line 0x50

        sim.Write(0, straddling, 0x11223344);

        Assert.That(sim.State(0, 0x40), Is.EqualTo(MesiState.Modified));
        Assert.That(sim.State(0, 0x50), Is.EqualTo(MesiState.Modified));
        Assert.That(sim.ReadValue(1, straddling), Is.EqualTo(0x11223344));
        Assert.That(sim.States(0x40), Is.EqualTo("SS"));
        Assert.That(sim.States(0x50), Is.EqualTo("SS"));
    }

    [Test]
    public void NonDefaultGeometry_Works()
    {
        var sim = new Simulator(new SimulatorOptions { LineSize = 64, NumberOfLines = 4, MemorySize = 4096 });

        sim.Write(0, 0x3C, 1);   // line 0x00, slot 0
        sim.Write(0, 0x100, 2);  // line 0x100, slot 0: evicts line 0x00
        sim.Write(1, 0x7E, 3);   // crosses lines 0x40 and 0x80

        Assert.That(sim.Memory.PeekInt32(0x3C), Is.EqualTo(1));
        Assert.That(sim.ReadValue(0, 0x3C), Is.EqualTo(1));
        Assert.That(sim.ReadValue(0, 0x100), Is.EqualTo(2));
        Assert.That(sim.ReadValue(0, 0x7E), Is.EqualTo(3));
    }

    [Test]
    public void AddressOutsideMemory_Throws()
    {
        var sim = new Simulator(new SimulatorOptions { MemorySize = 256 });

        Assert.That(() => sim.Read(0, 0x100), Throws.TypeOf<ArgumentOutOfRangeException>());
    }
}
