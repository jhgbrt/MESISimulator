using MESI_Simulator;

namespace Mesi.Core.Tests;

internal static class TestHelpers
{
    public static void Read(this Simulator sim, int cpu, MemoryAddress address, Register register = Register.A) =>
        sim.Run(cpu, p => p.Load(address, register));

    public static void Write(this Simulator sim, int cpu, MemoryAddress address, int value)
    {
        sim.Run(cpu, async p =>
        {
            p.SetRegisterValue(Register.C, value);
            await p.Store(Register.C, address);
        });
    }

    public static int ReadValue(this Simulator sim, int cpu, MemoryAddress address)
    {
        sim.Read(cpu, address);
        return sim.Processors[cpu].GetRegisterValue(Register.A);
    }

    public static MesiState State(this Simulator sim, int cpu, MemoryAddress address) =>
        sim.Processors[cpu].Cache.StateOf(address);

    public static string States(this Simulator sim, MemoryAddress address) =>
        string.Concat(sim.Processors.Select(p => p.Cache.StateOf(address).Letter()));

    /// <summary>Runs <paramref name="action"/> and returns the bus transactions it caused.</summary>
    public static List<BusTransaction> BusTraffic(this Simulator sim, Action action)
    {
        var mark = sim.Trace.Count;
        action();
        return sim.Trace.Skip(mark).OfType<BusTransaction>().ToList();
    }
}
