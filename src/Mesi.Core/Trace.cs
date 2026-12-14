namespace MESI_Simulator;

/// <summary>Something that happened in the simulated system, in order. The UI and the tests read these.</summary>
public abstract record TraceEvent;

/// <summary>The scheduler gave a turn to <paramref name="Actor"/>.</summary>
public sealed record StepStarted(int Step, Actor Actor) : TraceEvent
{
    public override string ToString() => $"--- step {Step}: {Actor}";
}

/// <summary>
/// One bus transaction. <paramref name="Shared"/> is the shared signal: some other cache held the line.
/// <paramref name="SuppliedByCache"/> is the cache that put the data on the bus, or null when memory supplied it
/// (or no data moved). <paramref name="MemoryUpdated"/> is true when memory took a copy of dirty data.
/// </summary>
public sealed record BusTransaction(
    int Initiator,
    BusOperation Operation,
    AlignedAddress Line,
    bool Shared,
    int? SuppliedByCache,
    bool MemoryUpdated) : TraceEvent
{
    public bool CarriesData => Operation is BusOperation.BusRd or BusOperation.BusRdX;

    public bool SuppliedByMemory => CarriesData && SuppliedByCache is null;

    public override string ToString()
    {
        var supplier = SuppliedByCache is { } c ? $", data from cache {c}" : SuppliedByMemory ? ", data from memory" : "";
        var shared = Operation == BusOperation.BusRd ? (Shared ? ", shared" : ", not shared") : "";
        var memory = MemoryUpdated ? ", memory updated" : "";
        return $"CPU {Initiator} {Operation} {Line}{shared}{supplier}{memory}";
    }
}

public sealed record LineStateChanged(int Cpu, AlignedAddress Line, MesiState From, MesiState To) : TraceEvent
{
    public override string ToString() => $"  cache {Cpu} line {Line}: {From.Letter()} -> {To.Letter()}";
}

public sealed record Loaded(int Cpu, MemoryAddress Address, Register Register, int Value) : TraceEvent
{
    public override string ToString() => $"CPU {Cpu} load [{Address}] -> {Register.ToString().ToLowerInvariant()} = {Value}";
}

public sealed record Stored(int Cpu, MemoryAddress Address, Register? Register, int Value) : TraceEvent
{
    public override string ToString() =>
        Register is { } r ? $"CPU {Cpu} store {r.ToString().ToLowerInvariant()} = {Value} -> [{Address}]" : $"CPU {Cpu} store {Value} -> [{Address}]";
}

public sealed record StoreBuffered(int Cpu, StoreBufferEntry Entry) : TraceEvent
{
    public override string ToString() => $"  CPU {Cpu} store buffer: queued {Entry}";
}

public sealed record StoreDrained(int Cpu, StoreBufferEntry Entry) : TraceEvent
{
    public override string ToString() => $"CPU {Cpu} store buffer: wrote {Entry} to cache";
}

public sealed record InvalidationQueued(int Cpu, AlignedAddress Line) : TraceEvent
{
    public override string ToString() => $"  cache {Cpu} invalidate queue: acknowledged {Line}, applies later";
}

public sealed record InvalidationApplied(int Cpu, AlignedAddress Line) : TraceEvent
{
    public override string ToString() => $"cache {Cpu} invalidate queue: applied {Line}";
}

public sealed record FenceExecuted(int Cpu, FenceKind Kind) : TraceEvent
{
    public override string ToString() => $"CPU {Cpu} {Kind.ToString().ToLowerInvariant()} fence";
}

/// <summary>Append-only event list that can insert at an earlier mark, so a bus transaction is listed before the snoop reactions it caused.</summary>
internal sealed class TraceLog
{
    private readonly List<TraceEvent> _events = [];

    public IReadOnlyList<TraceEvent> Events => _events;

    public int Mark() => _events.Count;

    public void Add(TraceEvent e) => _events.Add(e);

    public void Insert(int mark, TraceEvent e) => _events.Insert(mark, e);
}
