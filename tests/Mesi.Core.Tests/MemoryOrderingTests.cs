using MESI_Simulator;
using NUnit.Framework;

namespace Mesi.Core.Tests;

/// <summary>
/// Store buffers and invalidate queues, after Wikipedia, "MESI protocol", section Memory Barriers
/// (the scenarios are inspired by McKenney's "Memory Barriers" paper). MESI itself stays coherent;
/// these buffers sit outside it and let operations become visible out of program order.
/// </summary>
[TestFixture]
public class MemoryOrderingTests
{
    private static readonly MemoryAddress A = 0x40;
    private static readonly MemoryAddress B = 0x80;
    private static readonly MemoryAddress X = 0xC0;
    private static readonly MemoryAddress Y = 0x100;

    // ---- Store buffer basics ----

    [Test]
    public void StoreBuffer_ForwardsToOwnLoads_ButHidesFromOtherCpus()
    {
        var sim = new Simulator(new SimulatorOptions { StoreBufferMode = StoreBufferMode.Fifo });
        int own = -1, other = -1;
        sim.Start(
            async p => { p.SetRegisterValue(Register.A, 5); await p.Store(Register.A, A); await p.Load(A, Register.B); own = p.GetRegisterValue(Register.B); },
            async p => { await p.Load(A, Register.B); other = p.GetRegisterValue(Register.B); });

        sim.Step(Actor.Program(0));
        sim.Step(Actor.Program(0));
        sim.Step(Actor.Program(1));

        Assert.That(own, Is.EqualTo(5));
        Assert.That(other, Is.EqualTo(0));
        Assert.That(sim.Processors[0].StoreBuffer, Has.Count.EqualTo(1));
        Assert.That(sim.State(0, A), Is.EqualTo(MesiState.Invalid), "the store has not reached the cache");

        sim.RunToCompletion();
        Assert.That(sim.ReadValue(1, A), Is.EqualTo(5));
    }

    [Test]
    public void StoreBuffer_ForwardsPartialOverlapByteByByte()
    {
        var sim = new Simulator(new SimulatorOptions { StoreBufferMode = StoreBufferMode.Fifo });
        sim.Write(0, A, 0x11223344);
        var value = 0;
        sim.Start(async p =>
        {
            p.SetRegisterValue(Register.A, 0x55667788);
            await p.Store(Register.A, A.Offset(2)); // overwrites the top two bytes of A
            await p.Load(A, Register.B);
            value = p.GetRegisterValue(Register.B);
        });
        sim.Step(Actor.Program(0));
        sim.Step(Actor.Program(0));

        Assert.That(sim.Processors[0].StoreBuffer, Has.Count.EqualTo(1));
        Assert.That(value, Is.EqualTo(0x77883344));
    }

    [Test]
    public void StoreBuffer_ForwardsTheNewestOfTwoStoresToTheSameAddress()
    {
        var sim = new Simulator(new SimulatorOptions { StoreBufferMode = StoreBufferMode.Fifo });
        var value = 0;
        sim.Start(async p =>
        {
            p.SetRegisterValue(Register.A, 1);
            await p.Store(Register.A, A);
            p.SetRegisterValue(Register.A, 2);
            await p.Store(Register.A, A);
            await p.Load(A, Register.B);
            value = p.GetRegisterValue(Register.B);
        });
        for (var i = 0; i < 3; i++) sim.Step(Actor.Program(0));

        Assert.That(sim.Processors[0].StoreBuffer, Has.Count.EqualTo(2));
        Assert.That(value, Is.EqualTo(2));

        sim.RunToCompletion();
        Assert.That(sim.ReadValue(1, A), Is.EqualTo(2), "drained oldest first, so the newest store wins");
    }

    [TestCase(StoreBufferMode.Fifo)]
    [TestCase(StoreBufferMode.Unordered)]
    public void StoreOutsideMemory_IsRejectedBeforeItIsBuffered(StoreBufferMode mode)
    {
        var sim = new Simulator(new SimulatorOptions { StoreBufferMode = mode, MemorySize = 256 });

        Assert.That(() => sim.Write(0, 0xFE, 1), Throws.TypeOf<ArgumentOutOfRangeException>());
        Assert.That(sim.Processors[0].StoreBuffer, Is.Empty);
        Assert.That(sim.IsFinished, Is.True);
    }

    [Test]
    public void StoreFence_DrainsTheStoreBuffer()
    {
        var sim = new Simulator(new SimulatorOptions { StoreBufferMode = StoreBufferMode.Fifo });
        sim.Start(async p =>
        {
            p.SetRegisterValue(Register.A, 1);
            await p.Store(Register.A, A);
            await p.Store(Register.A, B);
            await p.Fence(FenceKind.Store);
        });
        sim.Step(Actor.Program(0));
        sim.Step(Actor.Program(0));
        Assert.That(sim.Processors[0].StoreBuffer, Has.Count.EqualTo(2));

        sim.Step(Actor.Program(0));

        Assert.That(sim.Processors[0].StoreBuffer, Is.Empty);
        Assert.That(sim.States(A), Is.EqualTo("MI"));
        Assert.That(sim.States(B), Is.EqualTo("MI"));
    }

    [Test]
    public void InvalidateQueue_AcknowledgesAtOnce_AppliesLater()
    {
        var sim = new Simulator(new SimulatorOptions { InvalidateQueues = true });
        sim.Read(0, A);
        sim.Read(1, A);
        sim.Start(
            async p => { p.SetRegisterValue(Register.A, 9); await p.Store(Register.A, A); },
            async p => { await p.Load(A, Register.A); });

        sim.Step(Actor.Program(0));

        Assert.That(sim.State(0, A), Is.EqualTo(MesiState.Modified));
        Assert.That(sim.Processors[1].Cache.InvalidateQueue, Is.EqualTo(new[] { new AlignedAddress(A.Value) }));
        Assert.That(sim.State(1, A), Is.EqualTo(MesiState.Shared), "still readable until the queue is processed");

        sim.Step(Actor.Program(1));
        Assert.That(sim.Processors[1].GetRegisterValue(Register.A), Is.EqualTo(0), "stale read");

        sim.Step(Actor.Invalidate(1));
        Assert.That(sim.State(1, A), Is.EqualTo(MesiState.Invalid));
        Assert.That(sim.IsFinished, Is.True);
        Assert.That(sim.ReadValue(1, A), Is.EqualTo(9));
    }

    [Test]
    public void LoadFence_AppliesQueuedInvalidations()
    {
        var sim = new Simulator(new SimulatorOptions { InvalidateQueues = true });
        sim.Read(0, A);
        sim.Read(1, A);
        var value = -1;
        sim.Start(
            async p => { p.SetRegisterValue(Register.A, 9); await p.Store(Register.A, A); },
            async p => { await p.Fence(FenceKind.Load); await p.Load(A, Register.A); value = p.GetRegisterValue(Register.A); });

        sim.Step(Actor.Program(0));
        sim.Step(Actor.Program(1));
        sim.Step(Actor.Program(1));

        Assert.That(value, Is.EqualTo(9));
    }

    // ---- Message passing: a = 1; b = 1  ||  while (b == 0); read a ----

    private static (Simulator Sim, Func<int> SeenA) MessagePassing(
        StoreBufferMode mode, bool invalidateQueues, FenceKind? writerFence, FenceKind? readerFence, bool aSharedInitially)
    {
        var sim = new Simulator(new SimulatorOptions { StoreBufferMode = mode, InvalidateQueues = invalidateQueues });
        // Setup: CPU 0 owns b; CPU 1 caches a (and CPU 0 too, when a is shared).
        sim.Write(0, B, 0);
        if (aSharedInitially) sim.Read(0, A);
        sim.Read(1, A);

        var seenA = -1;
        sim.Start(
            async p =>
            {
                p.SetRegisterValue(Register.A, 1);
                await p.Store(Register.A, A);
                if (writerFence is { } wf) await p.Fence(wf);
                await p.Store(Register.A, B);
            },
            async p =>
            {
                do await p.Load(B, Register.B);
                while (p.GetRegisterValue(Register.B) == 0);
                if (readerFence is { } rf) await p.Fence(rf);
                await p.Load(A, Register.A);
                seenA = p.GetRegisterValue(Register.A);
            });
        return (sim, () => seenA);
    }

    [Test]
    public void MessagePassing_UnorderedStoreBuffer_NoFence_CanFail()
    {
        var (sim, seenA) = MessagePassing(StoreBufferMode.Unordered, false, null, null, aSharedInitially: false);

        // a = 1 misses and is buffered; b = 1 hits an owned line and goes straight to the cache.
        foreach (var actor in new[] { Actor.Program(0), Actor.Program(0), Actor.Program(1), Actor.Program(1) })
            sim.Step(actor);

        Assert.That(seenA(), Is.EqualTo(0));
        sim.RunToCompletion();
        Assert.That(sim.ReadValue(1, A), Is.EqualTo(1));
    }

    [Test]
    public void MessagePassing_UnorderedStoreBuffer_StoreFence_AlwaysWorks([Range(0, 99)] int seed)
    {
        var (sim, seenA) = MessagePassing(StoreBufferMode.Unordered, false, FenceKind.Store, null, aSharedInitially: false);
        sim.Scheduler = new RandomScheduler(seed);

        sim.RunToCompletion();

        Assert.That(seenA(), Is.EqualTo(1));
    }

    [Test]
    public void MessagePassing_InvalidateQueue_StoreFenceOnly_CanFail()
    {
        var (sim, seenA) = MessagePassing(StoreBufferMode.Unordered, true, FenceKind.Store, null, aSharedInitially: true);

        // a = 1 is buffered; the fence drains it (BusUpgr, CPU 1 only queues the invalidation);
        // b = 1 goes to the cache; CPU 1 reads b == 1, then its stale copy of a.
        foreach (var actor in new[] { Actor.Program(0), Actor.Program(0), Actor.Program(0), Actor.Program(1), Actor.Program(1) })
            sim.Step(actor);

        Assert.That(seenA(), Is.EqualTo(0));
    }

    [Test]
    public void MessagePassing_InvalidateQueue_StoreAndLoadFence_AlwaysWorks([Range(0, 99)] int seed)
    {
        var (sim, seenA) = MessagePassing(StoreBufferMode.Unordered, true, FenceKind.Store, FenceKind.Load, aSharedInitially: true);
        sim.Scheduler = new RandomScheduler(seed);

        sim.RunToCompletion();

        Assert.That(seenA(), Is.EqualTo(1));
    }

    [Test]
    public void MessagePassing_FifoStoreBuffer_NoFence_AlwaysWorks([Range(0, 99)] int seed)
    {
        var (sim, seenA) = MessagePassing(StoreBufferMode.Fifo, false, null, null, aSharedInitially: false);
        sim.Scheduler = new RandomScheduler(seed);

        sim.RunToCompletion();

        Assert.That(seenA(), Is.EqualTo(1), "a FIFO store buffer keeps stores in order (TSO)");
    }

    // ---- Store buffering (Dekker): x = 1; r1 = y  ||  y = 1; r2 = x ----

    private static (Simulator Sim, Func<(int R1, int R2)> Result) StoreBuffering(FenceKind? fence)
    {
        var sim = new Simulator(new SimulatorOptions { StoreBufferMode = StoreBufferMode.Fifo });
        int r1 = -1, r2 = -1;
        sim.Start(
            async p =>
            {
                p.SetRegisterValue(Register.A, 1);
                await p.Store(Register.A, X);
                if (fence is { } f) await p.Fence(f);
                await p.Load(Y, Register.B);
                r1 = p.GetRegisterValue(Register.B);
            },
            async p =>
            {
                p.SetRegisterValue(Register.A, 1);
                await p.Store(Register.A, Y);
                if (fence is { } f) await p.Fence(f);
                await p.Load(X, Register.B);
                r2 = p.GetRegisterValue(Register.B);
            });
        return (sim, () => (r1, r2));
    }

    [Test]
    public void StoreBuffering_Fifo_NoFence_BothCanReadZero()
    {
        var (sim, result) = StoreBuffering(null);

        foreach (var actor in new[] { Actor.Program(0), Actor.Program(1), Actor.Program(0), Actor.Program(1) })
            sim.Step(actor);

        Assert.That(result(), Is.EqualTo((0, 0)));
    }

    [Test]
    public void StoreBuffering_Fifo_FullFence_NeverBothZero([Range(0, 99)] int seed)
    {
        var (sim, result) = StoreBuffering(FenceKind.Full);
        sim.Scheduler = new RandomScheduler(seed);

        sim.RunToCompletion();

        Assert.That(result(), Is.Not.EqualTo((0, 0)));
    }

    // ---- Each CPU always sees its own latest store (per-location coherence with buffers) ----

    [Test]
    public void FalseSharing_EachCpuSeesItsOwnLatestStore(
        [Values] StoreBufferMode mode, [Values] bool invalidateQueues, [Range(0, 9)] int seed)
    {
        const int cpus = 4;
        const int lines = 8;
        var sim = new Simulator(new SimulatorOptions
        {
            NumberOfProcessors = cpus,
            NumberOfLines = 4,
            MemorySize = 1024,
            StoreBufferMode = mode,
            InvalidateQueues = invalidateQueues,
        })
        { Scheduler = new RandomScheduler(seed) };
        var mismatches = new List<string>();
        var random = new Random(seed);

        // CPU c owns word c (bytes 4c..4c+3) of each of 8 lines: every line is shared by all CPUs.
        sim.Run(Enumerable.Range(0, cpus).Select(cpu =>
        {
            var programSeed = random.Next();
            return (Func<Processor, Task>)(async p =>
            {
                var r = new Random(programSeed);
                var mine = new int[lines];
                for (var i = 0; i < 150; i++)
                {
                    var line = r.Next(lines);
                    MemoryAddress address = (uint)(line * 16 + cpu * 4);
                    switch (r.Next(6))
                    {
                        case 0: await p.Fence((FenceKind)r.Next(1, 4)); break;
                        case 1 or 2:
                            mine[line] = r.Next();
                            p.SetRegisterValue(Register.A, mine[line]);
                            await p.Store(Register.A, address);
                            break;
                        case 3:
                            // Read someone else's word, just to move lines around.
                            await p.Load((uint)(line * 16 + r.Next(cpus) * 4), Register.C);
                            break;
                        default:
                            await p.Load(address, Register.B);
                            if (p.GetRegisterValue(Register.B) != mine[line])
                                mismatches.Add($"CPU {cpu} line {line}: got {p.GetRegisterValue(Register.B)}, expected {mine[line]}");
                            break;
                    }
                }
            });
        }).ToArray());

        Assert.That(mismatches, Is.Empty);
    }

    // ---- The buffers never break MESI itself ----

    [Test]
    public void RandomRuns_WithBuffers_KeepInvariantsAndEndCoherent(
        [Values] StoreBufferMode mode, [Values] bool invalidateQueues, [Range(0, 9)] int seed)
    {
        var sim = new Simulator(new SimulatorOptions
        {
            NumberOfProcessors = 3,
            NumberOfLines = 4,
            MemorySize = 256,
            StoreBufferMode = mode,
            InvalidateQueues = invalidateQueues,
        })
        { Scheduler = new RandomScheduler(seed) };
        var random = new Random(seed);

        sim.Run(sim.Processors.Select(_ =>
        {
            var programSeed = random.Next();
            return (Func<Processor, Task>)(async p =>
            {
                var r = new Random(programSeed);
                for (var i = 0; i < 100; i++)
                {
                    MemoryAddress address = (uint)r.Next(0, 63) * 4;
                    switch (r.Next(5))
                    {
                        case 0: await p.Fence((FenceKind)r.Next(1, 4)); break;
                        case 1 or 2: p.SetRegisterValue(Register.A, r.Next()); await p.Store(Register.A, address); break;
                        default: await p.Load(address, Register.B); break;
                    }
                }
            });
        }).ToArray());

        // Once everything has drained, all CPUs agree on every location.
        for (uint address = 0; address < 252; address += 4)
        {
            var values = Enumerable.Range(0, 3).Select(cpu => sim.ReadValue(cpu, address)).Distinct();
            Assert.That(values.Count(), Is.EqualTo(1), $"0x{address:x}");
        }
    }
}
