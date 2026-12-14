namespace MESI_Simulator;

/// <summary>
/// A snooping bus. It carries one transaction at a time, start to finish: every other cache snoops it,
/// the shared signal is the OR of their answers, a cache that holds the line supplies the data
/// (the lowest-numbered one wins arbitration), and memory supplies it when no cache does.
/// </summary>
public sealed class Bus
{
    private readonly List<Cache> _caches = [];
    private readonly Memory _memory;
    private readonly TraceLog _trace;

    internal Bus(Memory memory, TraceLog trace)
    {
        _memory = memory;
        _trace = trace;
    }

    internal void Connect(Cache cache) => _caches.Add(cache);

    internal BusResult Transact(Cache initiator, BusOperation operation, AlignedAddress line, byte[]? flushData = null)
    {
        var mark = _trace.Mark();
        var shared = false;
        int? supplier = null;
        byte[]? data = null;
        var memoryUpdated = false;

        if (operation == BusOperation.Flush)
        {
            _memory.WriteLine(line, flushData ?? throw new ArgumentNullException(nameof(flushData)));
            memoryUpdated = true;
        }

        foreach (var cache in _caches)
        {
            if (cache == initiator) continue;
            var response = cache.Snoop(initiator.Id, operation, line);
            shared |= response.HadCopy;
            if (response.Data is null) continue;
            if (response.Dirty)
            {
                _memory.WriteLine(line, response.Data);
                memoryUpdated = true;
            }
            if (supplier is null)
            {
                supplier = cache.Id;
                data = response.Data;
            }
        }

        if (operation is BusOperation.BusRd or BusOperation.BusRdX && data is null)
            data = _memory.ReadLine(line);

        _trace.Insert(mark, new BusTransaction(initiator.Id, operation, line, shared, supplier, memoryUpdated));
        return new BusResult(data, shared);
    }
}

internal readonly record struct BusResult(byte[]? Data, bool Shared);

/// <summary>A snooping cache's answer. <see cref="Data"/> is set when the cache puts the line on the bus.</summary>
internal readonly record struct SnoopResponse(bool HadCopy, byte[]? Data, bool Dirty)
{
    public static SnoopResponse None => default;
}
