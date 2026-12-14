namespace MESI_Simulator;

/// <summary>Requests a cache puts on the shared bus.</summary>
public enum BusOperation
{
    /// <summary>Read a line (read miss). Other caches report whether they hold it.</summary>
    BusRd,

    /// <summary>Read a line with intent to modify (write miss, "read for ownership"). Other copies are invalidated.</summary>
    BusRdX,

    /// <summary>Upgrade a Shared line to Modified (write hit on S). Other copies are invalidated; no data moves.</summary>
    BusUpgr,

    /// <summary>Write a Modified line back to memory when it is evicted.</summary>
    Flush,
}
