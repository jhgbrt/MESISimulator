namespace MESI_Simulator.Scenarios;

/// <summary>The scenarios used by the tutorial, the console demo and the tests.</summary>
public static class Catalog
{
    private static readonly Dictionary<string, uint> X = new() { ["x"] = 0x40 };
    private static readonly Dictionary<string, uint> MessageSymbols = new() { ["data"] = 0x40, ["flag"] = 0x80 };
    private static readonly Dictionary<string, uint> XY = new() { ["x"] = 0x40, ["y"] = 0x80 };

    public static Scenario FirstRead { get; } = new()
    {
        Id = "first-read",
        Title = "Read misses: Exclusive, then Shared",
        Summary = "CPU 0 reads x and nobody else has it, so its copy is Exclusive. When CPU 1 reads x, CPU 0 " +
                  "answers on the bus: both copies become Shared.",
        Symbols = X,
        Programs = ["ld a, [x]", "ld a, [x]"],
        Schedule = [Actor.Program(0), Actor.Program(1)],
        Expectations =
        [
            Expectation.States("x", "SS"),
            Expectation.BusCount(BusOperation.BusRd, 2),
        ],
    };

    public static Scenario WriteInvalidates { get; } = new()
    {
        Id = "write-invalidates",
        Title = "A write invalidates the other copies",
        Summary = "Both caches share x. CPU 1 writes it: a BusUpgr invalidates CPU 0's copy and CPU 1's becomes " +
                  "Modified. CPU 0 then reads x again; CPU 1 supplies the new value and writes it back to memory.",
        Symbols = X,
        Setup = [new(0, "ld a, [x]"), new(1, "ld a, [x]")],
        Programs = ["ld a, [x]", "st 1, [x]"],
        Schedule = [Actor.Program(1), Actor.Program(0)],
        Expectations =
        [
            Expectation.Register(0, Register.A, 1),
            Expectation.States("x", "SS"),
            Expectation.BusCount(BusOperation.BusUpgr, 1),
            Expectation.BusCount(BusOperation.BusRd, 1),
            Expectation.Memory("x", 1),
        ],
    };

    public static Scenario Wikipedia { get; } = new()
    {
        Id = "wikipedia",
        Title = "The Wikipedia example: R1 W1 R3 W3 R1 R3 R2",
        Summary = "Three processors use one location, in the order of table 1.3 of the Wikipedia article " +
                  "(its P1, P2, P3 are CPU 0, 1, 2 here). Compare each step with the table.",
        Options = new() { NumberOfProcessors = 3 },
        Symbols = X,
        Programs =
        [
            "ld a, [x]     ; R1\nst 1, [x]     ; W1\nld a, [x]     ; R1",
            "ld a, [x]     ; R2",
            "ld a, [x]     ; R3\nst 2, [x]     ; W3\nld a, [x]     ; R3",
        ],
        Schedule =
        [
            Actor.Program(0), Actor.Program(0), Actor.Program(2), Actor.Program(2),
            Actor.Program(0), Actor.Program(2), Actor.Program(1),
        ],
        Expectations =
        [
            Expectation.States("x", "SSS"),
            Expectation.Register(1, Register.A, 2),
            Expectation.Memory("x", 2),
            Expectation.BusCount(BusOperation.BusRd, 4),
            Expectation.BusCount(BusOperation.BusUpgr, 1),
        ],
    };

    private const string ReadModifyWrite = "ld a, [x]\nadd a, a, 1\nst a, [x]";

    public static Scenario ReadModifyWriteMesi { get; } = new()
    {
        Id = "rmw-mesi",
        Title = "Read, then write, under MESI",
        Summary = "CPU 0 reads x, adds one and writes it back. The read leaves the line Exclusive, so the " +
                  "write needs no bus transaction at all.",
        Symbols = X,
        Programs = [ReadModifyWrite],
        Expectations =
        [
            Expectation.TotalBusCount(1),
            Expectation.States("x", "MI"),
        ],
    };

    public static Scenario ReadModifyWriteMsi { get; } = ReadModifyWriteMesi with
    {
        Id = "rmw-msi",
        Title = "Read, then write, under MSI",
        Summary = "The same program without the Exclusive state. The read leaves the line Shared, so the write " +
                  "must ask the bus for ownership (BusUpgr) even though no other cache has a copy.",
        Options = new() { Protocol = Protocol.Msi },
        Expectations =
        [
            Expectation.TotalBusCount(2),
            Expectation.BusCount(BusOperation.BusUpgr, 1),
            Expectation.States("x", "MI"),
        ],
    };

    public static Scenario Eviction { get; } = new()
    {
        Id = "eviction",
        Title = "Evicting a Modified line writes it back",
        Summary = "x (0x0a0) and y (0x1a0) map to the same slot of the 16-line cache. CPU 0 writes x, then reads " +
                  "y: x must leave, and because it is Modified it is flushed to memory first. CPU 1 then reads x " +
                  "from memory.",
        Symbols = new Dictionary<string, uint> { ["x"] = 0x0A0, ["y"] = 0x1A0 },
        Programs = ["st 7, [x]\nld a, [y]", "ld b, [x]"],
        Schedule = [Actor.Program(0), Actor.Program(0), Actor.Program(1)],
        Expectations =
        [
            Expectation.BusCount(BusOperation.Flush, 1),
            Expectation.Register(1, Register.B, 7),
            Expectation.Memory("x", 7),
            Expectation.States("x", "IE"),
            Expectation.States("y", "EI"),
        ],
    };

    private const string Counter = """
            mov d, 3
        loop:
            ld a, [{0}]
            add a, a, 1
            st a, [{0}]
            add d, d, -1
            bne d, 0, loop
        """;

    public static Scenario FalseSharing { get; } = new()
    {
        Id = "false-sharing",
        Title = "False sharing: two counters in one line",
        Summary = "Each CPU increments its own counter three times, but x and y sit in the same cache line. " +
                  "Every write has to take the line away from the other cache.",
        Symbols = new Dictionary<string, uint> { ["x"] = 0x40, ["y"] = 0x44 },
        Programs = [string.Format(Counter, "x"), string.Format(Counter, "y")],
        Expectations =
        [
            Expectation.Register(0, Register.A, 3),
            Expectation.Register(1, Register.A, 3),
            Expectation.TotalBusCount(10),
        ],
    };

    public static Scenario SeparateLines { get; } = FalseSharing with
    {
        Id = "separate-lines",
        Title = "The same counters in separate lines",
        Summary = "The same programs with x and y in different lines. Each CPU fetches its line once and then " +
                  "works in its own cache.",
        Symbols = new Dictionary<string, uint> { ["x"] = 0x40, ["y"] = 0x80 },
        Expectations =
        [
            Expectation.Register(0, Register.A, 3),
            Expectation.Register(1, Register.A, 3),
            Expectation.TotalBusCount(2),
        ],
    };

    public static Scenario LostUpdate { get; } = new()
    {
        Id = "lost-update",
        Title = "Coherent, but not atomic: a lost update",
        Summary = "Both CPUs add 1 to the same x, three times each. Every load and store is coherent, yet x ends at 3, " +
                  "not 6: both CPUs read the same value before either writes it back. Coherence orders single loads " +
                  "and stores; it does not make a read-modify-write atomic.",
        Symbols = X,
        Programs = [string.Format(Counter, "x"), string.Format(Counter, "x")],
        Expectations =
        [
            Expectation.Register(0, Register.A, 3),
            Expectation.Register(1, Register.A, 3),
            Expectation.States("x", "IM"),
        ],
    };

    private static string Writer(string? fence) =>
        "st 1, [data]\n" + (fence is null ? "" : $"fence {fence}\n") + "st 1, [flag]";

    private static string Reader(string? fence) =>
        "wait:\n    ld a, [flag]\n    beq a, 0, wait\n" + (fence is null ? "" : $"fence {fence}\n") + "ld b, [data]";

    private static readonly SetupStep[] FlagOwnedByCpu0 = [new(0, "st 0, [flag]"), new(1, "ld a, [data]")];

    private static readonly SetupStep[] DataSharedFlagOwned = [new(0, "st 0, [flag]"), new(0, "ld a, [data]"), new(1, "ld a, [data]")];

    public static Scenario MessagePassingNoFence { get; } = new()
    {
        Id = "mp-store-buffer",
        Title = "Message passing with a store buffer, no fence",
        Summary = "CPU 0 writes data, then flag. CPU 1 waits for flag and reads data. CPU 0's store to data " +
                  "misses and waits in the store buffer; its store to flag hits an owned line and goes straight " +
                  "to the cache. CPU 1 sees the flag but still reads the old data.",
        Options = new() { StoreBufferMode = StoreBufferMode.Unordered },
        Symbols = MessageSymbols,
        Setup = FlagOwnedByCpu0,
        Programs = [Writer(null), Reader(null)],
        Schedule = [Actor.Program(0), Actor.Program(0), Actor.Program(1), Actor.Program(1)],
        Expectations = [Expectation.Register(1, Register.B, 0)],
    };

    public static Scenario MessagePassingStoreFence { get; } = MessagePassingNoFence with
    {
        Id = "mp-store-fence",
        Title = "Message passing with a store fence",
        Summary = "A store fence between the two writes empties the store buffer first, so data is visible " +
                  "before flag on every schedule.",
        Programs = [Writer("store"), Reader(null)],
        Schedule = [],
        ScheduleIndependent = true,
        Expectations = [Expectation.Register(1, Register.B, 1)],
    };

    public static Scenario MessagePassingInvalidateQueue { get; } = new()
    {
        Id = "mp-invalidate-queue",
        Title = "Message passing with an invalidate queue, store fence only",
        Summary = "Now both caches share data, and CPU 1 queues incoming invalidations. CPU 0's fenced store " +
                  "invalidates data, but CPU 1 only acknowledges it; it reads flag, then its stale copy of data.",
        Options = new() { StoreBufferMode = StoreBufferMode.Unordered, InvalidateQueues = true },
        Symbols = MessageSymbols,
        Setup = DataSharedFlagOwned,
        Programs = [Writer("store"), Reader(null)],
        Schedule = [Actor.Program(0), Actor.Program(0), Actor.Program(0), Actor.Program(1), Actor.Program(1)],
        Expectations = [Expectation.Register(1, Register.B, 0)],
    };

    public static Scenario MessagePassingBothFences { get; } = MessagePassingInvalidateQueue with
    {
        Id = "mp-both-fences",
        Title = "Message passing with a store fence and a load fence",
        Summary = "A load fence in the reader applies the queued invalidations before it reads data. With a " +
                  "fence on each side, the reader always sees the new data.",
        Programs = [Writer("store"), Reader("load")],
        Schedule = [],
        ScheduleIndependent = true,
        Expectations = [Expectation.Register(1, Register.B, 1)],
    };

    public static Scenario MessagePassingFifo { get; } = MessagePassingNoFence with
    {
        Id = "mp-fifo",
        Title = "Message passing with a FIFO store buffer (TSO)",
        Summary = "A store buffer that drains in order, like x86's, never lets flag overtake data, so message " +
                  "passing works without a fence.",
        Options = new() { StoreBufferMode = StoreBufferMode.Fifo },
        Schedule = [],
        ScheduleIndependent = true,
        Expectations = [Expectation.Register(1, Register.B, 1)],
    };

    public static Scenario StoreBuffering { get; } = new()
    {
        Id = "sb-fifo",
        Title = "Store buffering: both CPUs read 0",
        Summary = "Each CPU writes its own variable and then reads the other's. Both stores wait in the store " +
                  "buffers, so both loads read 0, an outcome no interleaving of the four operations allows. " +
                  "Even x86 does this.",
        Options = new() { StoreBufferMode = StoreBufferMode.Fifo },
        Symbols = XY,
        Programs = ["st 1, [x]\nld a, [y]", "st 1, [y]\nld a, [x]"],
        Schedule = [Actor.Program(0), Actor.Program(1), Actor.Program(0), Actor.Program(1)],
        Expectations =
        [
            Expectation.Register(0, Register.A, 0),
            Expectation.Register(1, Register.A, 0),
        ],
    };

    public static Scenario StoreBufferingFenced { get; } = StoreBuffering with
    {
        Id = "sb-fenced",
        Title = "Store buffering with full fences",
        Summary = "A full fence after each store drains the buffer before the load, so at least one CPU sees " +
                  "the other's write.",
        Programs = ["st 1, [x]\nfence\nld a, [y]", "st 1, [y]\nfence\nld a, [x]"],
        Schedule = [],
        ScheduleIndependent = true,
        Expectations =
        [
            Expectation.That("not both CPUs read 0", s =>
            {
                var r0 = s.Simulator.Processors[0].GetRegisterValue(Register.A);
                var r1 = s.Simulator.Processors[1].GetRegisterValue(Register.A);
                return (r0 != 0 || r1 != 0, $"CPU 0 a = {r0}, CPU 1 a = {r1}");
            }),
        ],
    };

    /// <summary>An empty machine for free play: no programs, three named lines, z conflicts with x.</summary>
    public static Scenario Playground { get; } = new()
    {
        Id = "playground",
        Title = "Playground",
        Summary = "Read and write x, y and z from any CPU and watch the states change. z maps to the same " +
                  "cache slot as x, so using one evicts the other.",
        Options = new() { NumberOfProcessors = 3 },
        Symbols = new Dictionary<string, uint> { ["x"] = 0x40, ["y"] = 0x80, ["z"] = 0x140 },
    };

    public static IReadOnlyList<Scenario> All { get; } =
    [
        FirstRead, WriteInvalidates, Wikipedia, ReadModifyWriteMesi, ReadModifyWriteMsi, Eviction,
        FalseSharing, SeparateLines, LostUpdate, MessagePassingNoFence, MessagePassingStoreFence, MessagePassingInvalidateQueue,
        MessagePassingBothFences, MessagePassingFifo, StoreBuffering, StoreBufferingFenced,
    ];

    public static Scenario? Find(string id) =>
        All.FirstOrDefault(s => s.Id == id) ?? (id == Playground.Id ? Playground : null);
}
