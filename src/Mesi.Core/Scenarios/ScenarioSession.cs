using MESI_Simulator.Programs;

namespace MESI_Simulator.Scenarios;

/// <summary>A user action in a session; the history of these is what step-back replays.</summary>
public abstract record SessionAction;

/// <summary>One scheduler step, by the actor that actually ran.</summary>
public sealed record StepAction(Actor Actor) : SessionAction;

/// <summary>A one-off program run to completion on one CPU (the playground's "read x" and "write x").</summary>
public sealed record AdHocAction(int Cpu, string Source) : SessionAction;

/// <summary>
/// An interactive run of a <see cref="Scenario"/>: step, run, step back, reset. Errors (a bad program,
/// a spinning loop, an address outside memory) are caught and exposed through <see cref="Error"/>
/// instead of thrown, so a UI can show them.
/// </summary>
public sealed class ScenarioSession
{
    private readonly List<SessionAction> _history = [];
    private readonly Func<IScheduler> _schedulerFactory;
    private ProgramExecution?[] _executions = [];

    public ScenarioSession(Scenario scenario, Func<IScheduler>? schedulerFactory = null)
    {
        Scenario = scenario;
        _schedulerFactory = schedulerFactory ?? (() => new RoundRobinScheduler());
        Reset();
    }

    public Scenario Scenario { get; }

    public Simulator Simulator { get; private set; } = null!;

    /// <summary>The program running on each CPU (null when idle).</summary>
    public IReadOnlyList<ProgramExecution?> Executions => _executions;

    public IReadOnlyList<SessionAction> History => _history;

    /// <summary>Trace entries produced by the setup; the scenario proper starts after these.</summary>
    public int SetupTraceLength { get; private set; }

    public IEnumerable<TraceEvent> MainTrace => Simulator.Trace.Skip(SetupTraceLength);

    public string? Error { get; private set; }

    public bool IsFinished => Error is null && Simulator.IsFinished;

    public bool CanStep => Error is null && !Simulator.IsFinished;

    public bool CanStepBack => _history.Count > 0;

    public IReadOnlyList<Actor> RunnableActors => Error is null ? Simulator.RunnableActors() : [];

    /// <summary>The actor the forced schedule wants next, if the schedule is not used up.</summary>
    public Actor? ScriptedNext
    {
        get
        {
            var steps = _history.OfType<StepAction>().Count();
            if (Error is not null || steps >= Scenario.Schedule.Count) return null;
            var next = Scenario.Schedule[steps];
            return Simulator.RunnableActors().Contains(next) ? next : null;
        }
    }

    public void Reset()
    {
        _history.Clear();
        Rebuild();
    }

    /// <summary>One step: the next forced-schedule actor if any, else the scheduler's choice.</summary>
    public bool Step()
    {
        if (!CanStep) return false;
        var actor = ScriptedNext ?? Simulator.Scheduler.Choose(Simulator.RunnableActors());
        return Step(actor);
    }

    public bool Step(Actor actor)
    {
        if (!CanStep) return false;
        _history.Add(new StepAction(actor));
        return Guard(() => Simulator.Step(actor));
    }

    public void RunToEnd(int maxSteps = 10_000)
    {
        for (var i = 0; i < maxSteps && CanStep; i++)
            Step();
        if (CanStep)
            Error = $"Still running after {maxSteps} steps; a program may be waiting for a value that never comes.";
    }

    /// <summary>Undoes the last action by replaying the others on a fresh machine.</summary>
    public bool StepBack()
    {
        if (!CanStepBack) return false;
        _history.RemoveAt(_history.Count - 1);
        Rebuild();
        return true;
    }

    /// <summary>Runs a one-off program on a CPU to completion. Only when nothing else is running.</summary>
    public bool Do(int cpu, string source)
    {
        if (Error is not null || !Simulator.IsFinished) return false;
        _history.Add(new AdHocAction(cpu, source));
        return Guard(() => RunAdHoc(cpu, source));
    }

    public IReadOnlyList<ExpectationResult> CheckExpectations() =>
        Scenario.Expectations.Select(e => e.Check(this)).ToList();

    public bool AllExpectationsMet => IsFinished && CheckExpectations().All(r => r.Passed);

    private void Rebuild()
    {
        Error = null;
        Simulator = new Simulator(Scenario.Options) { Scheduler = _schedulerFactory() };
        _executions = new ProgramExecution?[Simulator.Processors.Count];
        SetupTraceLength = 0;

        var ok = Guard(() =>
        {
            foreach (var step in Scenario.Setup)
                Simulator.Run(step.Cpu, new ProgramExecution(Assemble($"setup on CPU {step.Cpu}", step.Source)).Run);
            SetupTraceLength = Simulator.Trace.Count;

            _executions = Enumerable.Range(0, Simulator.Processors.Count)
                .Select(cpu => cpu < Scenario.Programs.Count && !string.IsNullOrWhiteSpace(Scenario.Programs[cpu])
                    ? new ProgramExecution(Assemble($"CPU {cpu} program", Scenario.Programs[cpu]!))
                    : null)
                .ToArray();
            Simulator.Start(_executions.Select(e => e is null ? null : (Func<Processor, Task>)e.Run).ToArray());
        });
        if (!ok) return;

        foreach (var action in _history)
        {
            var replayed = action switch
            {
                StepAction step => Guard(() => Simulator.Step(step.Actor)),
                AdHocAction adHoc => Guard(() => RunAdHoc(adHoc.Cpu, adHoc.Source)),
                _ => false,
            };
            if (!replayed) return;
        }
    }

    private void RunAdHoc(int cpu, string source) =>
        Simulator.Run(cpu, new ProgramExecution(Assemble($"CPU {cpu}", source)).Run);

    private AssembledProgram Assemble(string what, string source)
    {
        try
        {
            return Assembler.Assemble(source, Scenario.Symbols);
        }
        catch (AssemblyException e)
        {
            throw new InvalidOperationException($"{what}: {string.Join("; ", e.Errors)}", e);
        }
    }

    private bool Guard(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or ProtocolViolationException)
        {
            Error = e.Message;
            return false;
        }
    }
}
