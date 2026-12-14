using MESI_Simulator;
using NUnit.Framework;

namespace Mesi.Core.Tests;

/// <summary>
/// One test per cell of the MESI transition tables (Wikipedia, "MESI protocol", tables 1.1 and 1.2).
/// CPU 0 issues the request; CPU 1 is the observed other cache; CPU 2 helps set up Shared.
/// </summary>
[TestFixture]
public class ProtocolTableTests
{
    private static readonly MemoryAddress X = 0x100;

    private Simulator _sim = null!;

    [SetUp]
    public void SetUp() => _sim = new Simulator(new SimulatorOptions { NumberOfProcessors = 3 });

    // ---- Table 1.1: processor requests ----

    [Test]
    public void Invalid_PrRd_NoOtherCopy_IssuesBusRd_GoesExclusive_DataFromMemory()
    {
        var bus = _sim.BusTraffic(() => _sim.Read(0, X));

        Assert.That(bus, Has.Count.EqualTo(1));
        Assert.That(bus[0].Operation, Is.EqualTo(BusOperation.BusRd));
        Assert.That(bus[0].Shared, Is.False);
        Assert.That(bus[0].SuppliedByMemory, Is.True);
        Assert.That(_sim.State(0, X), Is.EqualTo(MesiState.Exclusive));
    }

    [Test]
    public void Invalid_PrRd_OtherCopy_IssuesBusRd_GoesShared_DataFromCache()
    {
        _sim.Read(1, X);

        var bus = _sim.BusTraffic(() => _sim.Read(0, X));

        Assert.That(bus.Single().Operation, Is.EqualTo(BusOperation.BusRd));
        Assert.That(bus.Single().Shared, Is.True);
        Assert.That(bus.Single().SuppliedByCache, Is.EqualTo(1));
        Assert.That(_sim.States(X), Is.EqualTo("SSI"));
    }

    [Test]
    public void Invalid_PrWr_IssuesBusRdX_GoesModified()
    {
        var bus = _sim.BusTraffic(() => _sim.Write(0, X, 7));

        Assert.That(bus.Single().Operation, Is.EqualTo(BusOperation.BusRdX));
        Assert.That(_sim.State(0, X), Is.EqualTo(MesiState.Modified));
        Assert.That(_sim.ReadValue(0, X), Is.EqualTo(7));
    }

    [Test]
    public void Exclusive_PrRd_Hit_NoBusTraffic()
    {
        _sim.Read(0, X);

        var bus = _sim.BusTraffic(() => _sim.Read(0, X));

        Assert.That(bus, Is.Empty);
        Assert.That(_sim.State(0, X), Is.EqualTo(MesiState.Exclusive));
    }

    [Test]
    public void Exclusive_PrWr_GoesModified_NoBusTraffic()
    {
        _sim.Read(0, X);

        var bus = _sim.BusTraffic(() => _sim.Write(0, X, 7));

        Assert.That(bus, Is.Empty);
        Assert.That(_sim.State(0, X), Is.EqualTo(MesiState.Modified));
        Assert.That(_sim.Memory.PeekInt32(X), Is.EqualTo(0), "write-back cache: memory is stale");
    }

    [Test]
    public void Shared_PrRd_Hit_NoBusTraffic()
    {
        _sim.Read(0, X);
        _sim.Read(1, X);

        var bus = _sim.BusTraffic(() => _sim.Read(0, X));

        Assert.That(bus, Is.Empty);
        Assert.That(_sim.States(X), Is.EqualTo("SSI"));
    }

    [Test]
    public void Shared_PrWr_IssuesBusUpgr_GoesModified_OthersInvalid()
    {
        _sim.Read(0, X);
        _sim.Read(1, X);

        var bus = _sim.BusTraffic(() => _sim.Write(0, X, 7));

        Assert.That(bus.Single().Operation, Is.EqualTo(BusOperation.BusUpgr));
        Assert.That(bus.Single().CarriesData, Is.False);
        Assert.That(_sim.States(X), Is.EqualTo("MII"));
    }

    [Test]
    public void Modified_PrRd_Hit_NoBusTraffic()
    {
        _sim.Write(0, X, 7);

        var bus = _sim.BusTraffic(() => Assert.That(_sim.ReadValue(0, X), Is.EqualTo(7)));

        Assert.That(bus, Is.Empty);
        Assert.That(_sim.State(0, X), Is.EqualTo(MesiState.Modified));
    }

    [Test]
    public void Modified_PrWr_Hit_NoBusTraffic()
    {
        _sim.Write(0, X, 7);

        var bus = _sim.BusTraffic(() => _sim.Write(0, X, 8));

        Assert.That(bus, Is.Empty);
        Assert.That(_sim.State(0, X), Is.EqualTo(MesiState.Modified));
        Assert.That(_sim.ReadValue(0, X), Is.EqualTo(8));
    }

    // ---- Table 1.2: snooped bus requests (cache 1 observes) ----

    [Test]
    public void Invalid_BusRd_IsIgnored()
    {
        var bus = _sim.BusTraffic(() => _sim.Read(0, X));

        Assert.That(bus.Single().Operation, Is.EqualTo(BusOperation.BusRd));
        Assert.That(bus.Single().Shared, Is.False, "an Invalid cache does not assert the shared signal");
        Assert.That(_sim.State(1, X), Is.EqualTo(MesiState.Invalid));
    }

    [Test]
    public void Invalid_BusRdX_IsIgnored()
    {
        var bus = _sim.BusTraffic(() => _sim.Write(0, X, 1));

        Assert.That(bus.Single().Operation, Is.EqualTo(BusOperation.BusRdX));
        Assert.That(bus.Single().SuppliedByMemory, Is.True);
        Assert.That(_sim.State(1, X), Is.EqualTo(MesiState.Invalid));
    }

    [Test]
    public void Invalid_BusUpgr_IsIgnored()
    {
        _sim.Read(0, X);
        _sim.Read(2, X);

        var bus = _sim.BusTraffic(() => _sim.Write(0, X, 1));

        Assert.That(bus.Single().Operation, Is.EqualTo(BusOperation.BusUpgr));
        Assert.That(_sim.States(X), Is.EqualTo("MII"));
    }

    [Test]
    public void Exclusive_BusRd_GoesShared_SuppliesData()
    {
        _sim.Read(1, X);

        var bus = _sim.BusTraffic(() => _sim.Read(0, X));

        Assert.That(bus.Single().SuppliedByCache, Is.EqualTo(1));
        Assert.That(bus.Single().MemoryUpdated, Is.False);
        Assert.That(_sim.States(X), Is.EqualTo("SSI"));
    }

    [Test]
    public void Exclusive_BusRdX_GoesInvalid_SuppliesData()
    {
        _sim.Read(1, X);

        var bus = _sim.BusTraffic(() => _sim.Write(0, X, 7));

        Assert.That(bus.Single().Operation, Is.EqualTo(BusOperation.BusRdX));
        Assert.That(bus.Single().SuppliedByCache, Is.EqualTo(1));
        Assert.That(_sim.States(X), Is.EqualTo("MII"));
    }

    [Test]
    public void Shared_BusRd_StaysShared()
    {
        _sim.Read(1, X);
        _sim.Read(2, X);

        _sim.Read(0, X);

        Assert.That(_sim.States(X), Is.EqualTo("SSS"));
    }

    [Test]
    public void Shared_BusRdX_GoesInvalid()
    {
        _sim.Read(1, X);
        _sim.Read(2, X);

        var bus = _sim.BusTraffic(() => _sim.Write(0, X, 7));

        Assert.That(bus.Single().Operation, Is.EqualTo(BusOperation.BusRdX));
        Assert.That(_sim.States(X), Is.EqualTo("MII"));
    }

    [Test]
    public void Shared_BusUpgr_GoesInvalid()
    {
        _sim.Read(0, X);
        _sim.Read(1, X);

        _sim.Write(0, X, 7);

        Assert.That(_sim.State(1, X), Is.EqualTo(MesiState.Invalid));
    }

    [Test]
    public void Modified_BusRd_GoesShared_SuppliesData_MemoryUpdated()
    {
        _sim.Write(1, X, 42);

        var bus = _sim.BusTraffic(() => Assert.That(_sim.ReadValue(0, X), Is.EqualTo(42)));

        Assert.That(bus.Single().SuppliedByCache, Is.EqualTo(1));
        Assert.That(bus.Single().MemoryUpdated, Is.True);
        Assert.That(_sim.Memory.PeekInt32(X), Is.EqualTo(42));
        Assert.That(_sim.States(X), Is.EqualTo("SSI"));
    }

    [Test]
    public void Modified_BusRdX_GoesInvalid_SuppliesData_MemoryUpdated()
    {
        _sim.Write(1, X, 42);

        var bus = _sim.BusTraffic(() => _sim.Write(0, X.Offset(4), 7));

        Assert.That(bus.Single().Operation, Is.EqualTo(BusOperation.BusRdX));
        Assert.That(bus.Single().SuppliedByCache, Is.EqualTo(1));
        Assert.That(bus.Single().MemoryUpdated, Is.True);
        Assert.That(_sim.States(X), Is.EqualTo("MII"));
        Assert.That(_sim.ReadValue(0, X), Is.EqualTo(42), "the other bytes of the line came from cache 1");
    }

    // ---- MSI vs MESI: the point of the E state ----

    [Test]
    public void ReadThenWrite_WithoutSharers_CostsOneBusTransaction()
    {
        var bus = _sim.BusTraffic(() =>
        {
            _sim.Read(0, X);
            _sim.Write(0, X, 1);
        });

        Assert.That(bus.Select(t => t.Operation), Is.EqualTo(new[] { BusOperation.BusRd }));
    }
}
