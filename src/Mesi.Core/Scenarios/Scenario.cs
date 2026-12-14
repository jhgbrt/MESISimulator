using MESI_Simulator.Programs;

namespace MESI_Simulator.Scenarios;

/// <summary>A program run to completion on one CPU before the scenario proper starts.</summary>
public sealed record SetupStep(int Cpu, string Source);

/// <summary>
/// A ready-made experiment: machine options, named addresses, setup, one program per CPU, an optional
/// forced schedule (applied first, then the scheduler takes over) and the expected outcome.
/// The console demo, the tests and the web pages all use the same scenarios.
/// </summary>
public sealed record Scenario
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    /// <summary>One or two sentences: what the scenario shows.</summary>
    public required string Summary { get; init; }

    public SimulatorOptions Options { get; init; } = new();

    /// <summary>Names usable in programs, like <c>[x]</c>, and shown in the memory view.</summary>
    public IReadOnlyDictionary<string, uint> Symbols { get; init; } = new Dictionary<string, uint>();

    public IReadOnlyList<SetupStep> Setup { get; init; } = [];

    /// <summary>Program source per CPU; null or empty leaves the CPU idle.</summary>
    public IReadOnlyList<string?> Programs { get; init; } = [];

    public IReadOnlyList<Actor> Schedule { get; init; } = [];

    public IReadOnlyList<Expectation> Expectations { get; init; } = [];

    /// <summary>The expectations hold on every schedule, not only the forced or default one. The tests check this with random schedules.</summary>
    public bool ScheduleIndependent { get; init; }

    public MemoryAddress Resolve(string location)
    {
        if (Symbols.TryGetValue(location, out var address)) return address;
        var program = Assembler.Assemble($"ld a, [{location}]", Symbols);
        return ((LoadInstruction)program.Instructions[0]).Address;
    }

    public string NameOf(MemoryAddress address) =>
        Symbols.FirstOrDefault(s => s.Value == address.Value).Key ?? address.ToString();
}
