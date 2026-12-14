using MESI_Simulator;
using NUnit.Framework;

namespace Mesi.Core.Tests;

/// <summary>
/// Wikipedia, "MESI protocol", section Operation, table 1.3: R1 W1 R3 W3 R1 R3 R2 on one location,
/// all caches initially empty. P1, P2, P3 are CPU 0, 1, 2.
/// </summary>
[TestFixture]
public class WikipediaTraceTests
{
    private static readonly MemoryAddress X = 0x40;

    [Test]
    public void Table_1_3()
    {
        var sim = new Simulator(new SimulatorOptions { NumberOfProcessors = 3 });

        Step(sim, () => sim.Read(0, X), "EII", BusOperation.BusRd, supplier: null);
        Step(sim, () => sim.Write(0, X, 1), "MII", bus: null, supplier: null);
        Step(sim, () => sim.Read(2, X), "SIS", BusOperation.BusRd, supplier: 0, memoryUpdated: true);
        Assert.That(sim.Memory.PeekInt32(X), Is.EqualTo(1), "step 3 writes P1's data back to memory");
        Step(sim, () => sim.Write(2, X, 2), "IIM", BusOperation.BusUpgr, supplier: null);
        Step(sim, () => sim.Read(0, X), "SIS", BusOperation.BusRd, supplier: 2, memoryUpdated: true);
        Assert.That(sim.Memory.PeekInt32(X), Is.EqualTo(2), "step 5 writes P3's data back to memory");
        Step(sim, () => sim.Read(2, X), "SIS", bus: null, supplier: null);
        // Step 7: P1 and P3 both hold S and both could supply; the lowest-numbered cache wins arbitration.
        Step(sim, () => sim.Read(1, X), "SSS", BusOperation.BusRd, supplier: 0);

        Assert.That(sim.ReadValue(1, X), Is.EqualTo(2));
    }

    private static void Step(Simulator sim, Action request, string states, BusOperation? bus, int? supplier, bool memoryUpdated = false)
    {
        var traffic = sim.BusTraffic(request);

        Assert.That(sim.States(X), Is.EqualTo(states));
        if (bus is null)
        {
            Assert.That(traffic, Is.Empty);
            return;
        }
        Assert.That(traffic, Has.Count.EqualTo(1));
        Assert.That(traffic[0].Operation, Is.EqualTo(bus));
        Assert.That(traffic[0].SuppliedByCache, Is.EqualTo(supplier));
        Assert.That(traffic[0].MemoryUpdated, Is.EqualTo(memoryUpdated));
    }
}
