namespace MESI_Simulator;

public enum Protocol
{
    /// <summary>Modified, Exclusive, Shared, Invalid: a read miss with no other copy gets Exclusive.</summary>
    Mesi,

    /// <summary>Modified, Shared, Invalid: every read miss gets Shared, so a later write always needs the bus.</summary>
    Msi,
}
