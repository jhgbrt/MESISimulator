namespace MESI_Simulator;

public enum ActorKind
{
    /// <summary>The program on a CPU runs its next memory operation (and the register work after it).</summary>
    Program,

    /// <summary>A CPU's store buffer writes its oldest entry to the cache.</summary>
    DrainStoreBuffer,

    /// <summary>A CPU's cache applies its oldest queued invalidation.</summary>
    ApplyInvalidation,
}

/// <summary>Something the scheduler can give a turn to. Each turn is atomic.</summary>
public readonly record struct Actor(int Cpu, ActorKind Kind)
{
    public static Actor Program(int cpu) => new(cpu, ActorKind.Program);

    public static Actor Drain(int cpu) => new(cpu, ActorKind.DrainStoreBuffer);

    public static Actor Invalidate(int cpu) => new(cpu, ActorKind.ApplyInvalidation);

    public override string ToString() => Kind switch
    {
        ActorKind.Program => $"CPU {Cpu} program",
        ActorKind.DrainStoreBuffer => $"CPU {Cpu} store buffer",
        _ => $"CPU {Cpu} invalidate queue",
    };
}

/// <summary>Chooses which runnable actor goes next.</summary>
public interface IScheduler
{
    Actor Choose(IReadOnlyList<Actor> runnable);

    /// <summary>Called for every step, including steps where the actor was chosen by hand.</summary>
    void Observe(Actor actor) { }
}

/// <summary>
/// Cycles through all actors in a fixed order (programs, then store buffers, then invalidate queues),
/// skipping those that cannot run.
/// </summary>
public sealed class RoundRobinScheduler : IScheduler
{
    private Actor? _last;

    public Actor Choose(IReadOnlyList<Actor> runnable)
    {
        var ordered = runnable.OrderBy(Order).ToList();
        return _last is { } last ? ordered.FirstOrDefault(a => Order(a) > Order(last), ordered[0]) : ordered[0];
    }

    public void Observe(Actor actor) => _last = actor;

    private static int Order(Actor a) => (int)a.Kind * 1024 + a.Cpu;
}

/// <summary>
/// Picks a runnable actor at random. Each choice depends only on the seed and the number of steps taken so
/// far, so the same seed gives the same run, also after a replay (step back) on a fresh scheduler.
/// </summary>
public sealed class RandomScheduler(int seed) : IScheduler
{
    private int _steps;

    public Actor Choose(IReadOnlyList<Actor> runnable) =>
        runnable[new Random(unchecked(seed * 486_187_739 + _steps)).Next(runnable.Count)];

    public void Observe(Actor actor) => _steps++;
}
