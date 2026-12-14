namespace MESI_Simulator;

/// <summary>How a processor's stores reach its cache.</summary>
public enum StoreBufferMode
{
    /// <summary>No store buffer: a store writes the cache immediately, stalling for any bus transaction.</summary>
    None,

    /// <summary>
    /// Every store is queued and written to the cache later, oldest first. Stores stay in program order
    /// (as on x86, TSO), but a later load can complete before an earlier store is visible.
    /// </summary>
    Fifo,

    /// <summary>
    /// Stores that miss (or hit a Shared line) are queued; a store to a line the cache already owns
    /// (Exclusive or Modified) with nothing queued for that line goes straight to the cache.
    /// Stores can therefore become visible out of program order. Inspired by the examples in
    /// Paul McKenney's "Memory Barriers: a Hardware View for Software Hackers" (not checked against the paper).
    /// </summary>
    Unordered,
}

/// <summary>Which buffers a fence empties.</summary>
[Flags]
public enum FenceKind
{
    /// <summary>Write barrier: drain the store buffer.</summary>
    Store = 1,

    /// <summary>Read barrier: apply every queued invalidation.</summary>
    Load = 2,

    /// <summary>Both.</summary>
    Full = Store | Load,
}

/// <summary>A pending store; never crosses a line boundary.</summary>
public sealed record StoreBufferEntry(MemoryAddress Address, byte[] Data)
{
    public bool Covers(MemoryAddress address) =>
        address.Value >= Address.Value && address.Value < Address.Value + (uint)Data.Length;

    public override string ToString() => $"[{Address}] <- {Convert.ToHexString(Data)}";
}
