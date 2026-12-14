namespace MESI_Simulator.Scenarios;

public sealed record ExpectationResult(Expectation Expectation, bool Passed, string Actual);

/// <summary>Something that should be true once a scenario has run to the end.</summary>
public abstract record Expectation
{
    public abstract string Description { get; }

    public ExpectationResult Check(ScenarioSession session)
    {
        var (passed, actual) = Evaluate(session);
        return new ExpectationResult(this, passed, actual);
    }

    protected abstract (bool Passed, string Actual) Evaluate(ScenarioSession session);

    /// <summary>A register of a CPU holds a value.</summary>
    public static Expectation Register(int cpu, Register register, int value) => new RegisterIs(cpu, register, value);

    /// <summary>The MESI state of a location in every cache, as letters (CPU 0 first), for example "SIS".</summary>
    public static Expectation States(string location, string letters) => new StatesAre(location, letters);

    /// <summary>Main memory holds a 32-bit value at a location.</summary>
    public static Expectation Memory(string location, int value) => new MemoryIs(location, value);

    /// <summary>The number of bus transactions of one kind after setup.</summary>
    public static Expectation BusCount(BusOperation operation, int count) => new BusCountIs(operation, count);

    /// <summary>The total number of bus transactions after setup.</summary>
    public static Expectation TotalBusCount(int count) => new BusCountIs(null, count);

    public static Expectation That(string description, Func<ScenarioSession, (bool Passed, string Actual)> check) =>
        new Custom(description, check);

    private sealed record RegisterIs(int Cpu, Register Reg, int Value) : Expectation
    {
        public override string Description => $"CPU {Cpu} register {Reg.ToString().ToLowerInvariant()} = {Value}";

        protected override (bool, string) Evaluate(ScenarioSession s)
        {
            var actual = s.Simulator.Processors[Cpu].GetRegisterValue(Reg);
            return (actual == Value, actual.ToString());
        }
    }

    private sealed record StatesAre(string Location, string Letters) : Expectation
    {
        public override string Description => $"{Location} is {string.Join(" ", Letters.Select((l, i) => $"{l} in cache {i}"))}";

        protected override (bool, string) Evaluate(ScenarioSession s)
        {
            var address = s.Scenario.Resolve(Location);
            var actual = string.Concat(s.Simulator.Processors.Select(p => p.Cache.StateOf(address).Letter()));
            return (actual == Letters, actual);
        }
    }

    private sealed record MemoryIs(string Location, int Value) : Expectation
    {
        public override string Description => $"memory holds {Location} = {Value}";

        protected override (bool, string) Evaluate(ScenarioSession s)
        {
            var actual = s.Simulator.Memory.PeekInt32(s.Scenario.Resolve(Location));
            return (actual == Value, actual.ToString());
        }
    }

    private sealed record BusCountIs(BusOperation? Operation, int Count) : Expectation
    {
        public override string Description => Operation is { } op
            ? $"{Count} {op} transaction{(Count == 1 ? "" : "s")}"
            : $"{Count} bus transaction{(Count == 1 ? "" : "s")} in total";

        protected override (bool, string) Evaluate(ScenarioSession s)
        {
            var actual = s.MainTrace.OfType<BusTransaction>().Count(t => Operation is null || t.Operation == Operation);
            return (actual == Count, actual.ToString());
        }
    }

    private sealed record Custom(string Text, Func<ScenarioSession, (bool, string)> Predicate) : Expectation
    {
        public override string Description => Text;

        protected override (bool, string) Evaluate(ScenarioSession s) => Predicate(s);
    }
}
