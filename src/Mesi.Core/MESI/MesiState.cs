namespace MESI_Simulator;

/// <summary>State of one cache line in one cache.</summary>
public enum MesiState
{
    /// <summary>The line holds no valid data.</summary>
    Invalid,

    /// <summary>Clean; other caches may also hold it.</summary>
    Shared,

    /// <summary>Clean, and no other cache holds it.</summary>
    Exclusive,

    /// <summary>Dirty (memory is stale), and no other cache holds it.</summary>
    Modified,
}

public static class MesiStateExtensions
{
    public static char Letter(this MesiState state) => state switch
    {
        MesiState.Modified => 'M',
        MesiState.Exclusive => 'E',
        MesiState.Shared => 'S',
        _ => 'I',
    };
}
