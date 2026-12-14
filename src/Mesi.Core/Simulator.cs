using System.Runtime.ExceptionServices;

namespace MESI_Simulator;

public sealed record SimulatorOptions
{
    public int NumberOfProcessors { get; init; } = 2;

    public int LineSize { get; init; } = 16;

    public int NumberOfLines { get; init; } = 16;

    public int MemorySize { get; init; } = 16 * 1024;

    public StoreBufferMode StoreBufferMode { get; init; } = StoreBufferMode.None;

    public bool InvalidateQueues { get; init; }

    /// <summary>MESI, or MSI for comparison (a read miss never gets Exclusive).</summary>
    public Protocol Protocol { get; init; } = Protocol.Mesi;

    /// <summary>Check the MESI invariants after every step and throw <see cref="ProtocolViolationException"/> if one fails.</summary>
    public bool CheckInvariants { get; init; } = true;
}

/// <summary>
/// A shared-memory multiprocessor. It is single-threaded and deterministic: each program runs on its own
/// processor, and the scheduler interleaves them one memory operation at a time. Store buffers and
/// invalidate queues get turns of their own, so their delays are visible and controllable.
/// </summary>
public sealed class Simulator
{
    private static readonly AsyncLocal<int?> CurrentCpu = new();

    private readonly TraceLog _trace = new();
    private readonly Processor[] _processors;
    private readonly TaskCompletionSource?[] _waiting;
    private readonly Task?[] _programs;

    public Simulator(SimulatorOptions? options = null)
    {
        Options = options ?? new SimulatorOptions();
        if (Options.NumberOfProcessors < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "There must be at least one processor.");

        Geometry = new CacheGeometry(Options.LineSize, Options.NumberOfLines);
        Memory = new Memory(Options.MemorySize, Options.LineSize);
        Bus = new Bus(Memory, _trace);
        _processors = Enumerable.Range(0, Options.NumberOfProcessors)
            .Select(i => new Processor(i, new Cache(i, Geometry, Bus, Options.Protocol, Options.InvalidateQueues, _trace), Options.StoreBufferMode, this, _trace))
            .ToArray();
        _waiting = new TaskCompletionSource?[_processors.Length];
        _programs = new Task?[_processors.Length];
    }

    public SimulatorOptions Options { get; }

    public CacheGeometry Geometry { get; }

    public Memory Memory { get; }

    public Bus Bus { get; }

    public IReadOnlyList<Processor> Processors => _processors;

    public IReadOnlyList<TraceEvent> Trace => _trace.Events;

    public IScheduler Scheduler { get; set; } = new RoundRobinScheduler();

    public int StepCount { get; private set; }

    /// <summary>True when every program has finished and every store buffer and invalidate queue is empty.</summary>
    public bool IsFinished => RunnableActors().Count == 0;

    /// <summary>
    /// Starts one program per processor: <c>programs[i]</c> runs on processor i; a null entry leaves it idle.
    /// Each program runs up to its first memory operation. Programs may only await <see cref="Processor"/>
    /// operations of their own processor.
    /// </summary>
    public void Start(params Func<Processor, Task>?[] programs)
    {
        if (programs.Length > _processors.Length)
            throw new ArgumentException($"{programs.Length} programs for {_processors.Length} processors.", nameof(programs));
        if (!IsFinished)
            throw new InvalidOperationException("The previous run has not finished.");

        for (var cpu = 0; cpu < programs.Length; cpu++)
        {
            if (programs[cpu] is not { } program) continue;
            var processor = _processors[cpu];
            WithoutSynchronizationContext(() =>
            {
                CurrentCpu.Value = processor.Id;
                _programs[processor.Id] = program(processor);
                CurrentCpu.Value = null;
            });
            CheckProgram(cpu);
        }
    }

    /// <summary>Runs one program on one processor to completion.</summary>
    public void Run(int cpu, Func<Processor, Task> program)
    {
        var programs = new Func<Processor, Task>?[cpu + 1];
        programs[cpu] = program;
        Run(programs);
    }

    /// <summary>Starts the programs and runs until everything has finished.</summary>
    public void Run(params Func<Processor, Task>?[] programs)
    {
        Start(programs);
        RunToCompletion();
    }

    public void RunToCompletion(int maxSteps = 100_000)
    {
        var limit = StepCount + maxSteps;
        while (!IsFinished)
        {
            if (StepCount >= limit)
                throw new InvalidOperationException($"Not finished after {maxSteps} steps; a program may be spinning on a value that never changes.");
            Step();
        }
    }

    public IReadOnlyList<Actor> RunnableActors()
    {
        var result = new List<Actor>();
        for (var cpu = 0; cpu < _processors.Length; cpu++)
        {
            if (_waiting[cpu] is not null) result.Add(Actor.Program(cpu));
            if (_processors[cpu].StoreBuffer.Count > 0) result.Add(Actor.Drain(cpu));
            if (_processors[cpu].Cache.InvalidateQueue.Count > 0) result.Add(Actor.Invalidate(cpu));
        }
        return result;
    }

    /// <summary>Gives one turn to the actor the <see cref="Scheduler"/> chooses. Returns false when nothing can run.</summary>
    public bool Step()
    {
        var runnable = RunnableActors();
        if (runnable.Count == 0) return false;
        Step(Scheduler.Choose(runnable));
        return true;
    }

    /// <summary>Gives one turn to <paramref name="actor"/>, which must be runnable.</summary>
    public void Step(Actor actor)
    {
        if (!RunnableActors().Contains(actor))
            throw new InvalidOperationException($"{actor} cannot run now.");

        StepCount++;
        Scheduler.Observe(actor);
        _trace.Add(new StepStarted(StepCount, actor));
        var processor = _processors[actor.Cpu];
        switch (actor.Kind)
        {
            case ActorKind.Program:
                var turn = _waiting[actor.Cpu]!;
                _waiting[actor.Cpu] = null;
                WithoutSynchronizationContext(turn.SetResult);
                CheckProgram(actor.Cpu);
                break;
            case ActorKind.DrainStoreBuffer:
                processor.DrainOne();
                break;
            case ActorKind.ApplyInvalidation:
                processor.Cache.ApplyOldestInvalidation();
                break;
        }

        if (Options.CheckInvariants)
            CheckInvariants();
    }

    /// <summary>
    /// Checks the MESI invariants: a line in M or E is in no other cache, and clean copies (E, S) match memory.
    /// Lines with a queued invalidation are already dead and are skipped.
    /// </summary>
    public void CheckInvariants()
    {
        var copies = _processors
            .SelectMany(p => p.Cache.Lines
                .Where(l => l.State != MesiState.Invalid && !p.Cache.HasPendingInvalidation(l.Tag))
                .Select(l => (Cpu: p.Id, Line: l)))
            .GroupBy(c => c.Line.Tag);

        foreach (var group in copies)
        {
            var holders = group.ToList();
            var owners = holders.Where(h => h.Line.State is MesiState.Modified or MesiState.Exclusive).ToList();
            if (owners.Count > 0 && holders.Count > 1)
                throw new ProtocolViolationException(
                    $"Line {group.Key}: {string.Join(", ", holders.Select(h => $"cache {h.Cpu} {h.Line.State}"))}.");

            var memory = Memory.Peek(new MemoryAddress(group.Key.Value), Geometry.LineSize);
            foreach (var (cpu, line) in holders.Where(h => h.Line.State != MesiState.Modified))
                if (!line.Data.AsSpan().SequenceEqual(memory))
                    throw new ProtocolViolationException($"Line {group.Key}: clean copy in cache {cpu} differs from memory.");
        }
    }

    internal Task WaitForTurn(int cpu)
    {
        if (CurrentCpu.Value != cpu)
            throw new InvalidOperationException($"CPU {cpu} can only be used from the program running on it.");
        if (_waiting[cpu] is not null)
            throw new InvalidOperationException($"CPU {cpu} already has an operation waiting; await each operation before starting the next.");
        var turn = new TaskCompletionSource();
        _waiting[cpu] = turn;
        return turn.Task;
    }

    private void CheckProgram(int cpu)
    {
        var program = _programs[cpu];
        if (program is null) return;
        if (program.IsFaulted)
        {
            _programs[cpu] = null;
            ExceptionDispatchInfo.Throw(program.Exception!.InnerException!);
        }
        if (program.IsCompleted)
        {
            _programs[cpu] = null;
            return;
        }
        if (_waiting[cpu] is null)
            throw new InvalidOperationException($"The program on CPU {cpu} awaited something other than a processor operation.");
    }

    /// <summary>
    /// Program continuations must run inline, inside the step that resumed them. Without a synchronization
    /// context (as in Blazor or a UI app) they do.
    /// </summary>
    private static void WithoutSynchronizationContext(Action action)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try { action(); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
}
