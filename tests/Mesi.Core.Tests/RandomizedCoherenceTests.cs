using System.Buffers.Binary;
using MESI_Simulator;
using NUnit.Framework;

namespace Mesi.Core.Tests;

/// <summary>
/// Random programs on random schedules, with a small cache so lines are evicted often. The simulator
/// checks the MESI invariants after every step; these tests also check that every load returns the
/// value of the most recent store to each byte (coherence), using a flat reference memory.
/// </summary>
[TestFixture]
public class RandomizedCoherenceTests
{
    private const int MemorySize = 512;

    [Test]
    public void EveryLoadSeesTheLatestStore([Range(0, 49)] int seed)
    {
        var sim = new Simulator(new SimulatorOptions
        {
            NumberOfProcessors = 4,
            LineSize = 16,
            NumberOfLines = 4,
            MemorySize = MemorySize,
        })
        { Scheduler = new RandomScheduler(seed) };

        var reference = new byte[MemorySize];
        var random = new Random(seed);
        var mismatches = new List<string>();

        sim.Run(sim.Processors.Select(_ => Program(random.Next(), reference, mismatches)).ToArray());

        Assert.That(mismatches, Is.Empty);
        sim.CheckInvariants();
    }

    private static Func<Processor, Task> Program(int seed, byte[] reference, List<string> mismatches) => async p =>
    {
        var random = new Random(seed);
        for (var i = 0; i < 200; i++)
        {
            // Mostly aligned ints, sometimes unaligned ones that may straddle two lines.
            var address = (uint)random.Next(0, MemorySize - 4);
            if (random.Next(4) != 0) address &= ~3u;

            if (random.Next(2) == 0)
            {
                var value = random.Next();
                p.SetRegisterValue(Register.A, value);
                await p.Store(Register.A, address);
                // This runs in the same atomic step as the store.
                BinaryPrimitives.WriteInt32LittleEndian(reference.AsSpan((int)address), value);
            }
            else
            {
                await p.Load(address, Register.B);
                var expected = BinaryPrimitives.ReadInt32LittleEndian(reference.AsSpan((int)address));
                var actual = p.GetRegisterValue(Register.B);
                if (actual != expected)
                    mismatches.Add($"CPU {p.Id} load 0x{address:x}: got {actual}, expected {expected}");
            }
        }
    };

    [Test]
    public void RunsAreDeterministic()
    {
        string Run()
        {
            var sim = new Simulator(new SimulatorOptions { NumberOfProcessors = 3, NumberOfLines = 4, MemorySize = MemorySize })
            {
                Scheduler = new RandomScheduler(7),
            };
            var random = new Random(7);
            sim.Run(sim.Processors.Select(_ => Program(random.Next(), new byte[MemorySize], [])).ToArray());
            return string.Join("\n", sim.Trace);
        }

        var first = Run();
        var second = Run();

        Assert.That(second, Is.EqualTo(first));
    }
}
