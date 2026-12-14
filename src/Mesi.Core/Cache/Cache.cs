namespace MESI_Simulator;

/// <summary>
/// A direct-mapped, write-back cache that follows MESI. Processor requests are <see cref="Read"/> and
/// <see cref="Write"/>; bus requests from other caches arrive through <see cref="Snoop"/>.
/// <para>
/// With an invalidate queue, a snooped invalidation of a Shared line is acknowledged at once but applied
/// later. Until then the line stays readable (with possibly stale data) but is invisible to the bus.
/// </para>
/// </summary>
public sealed class Cache
{
    private readonly CacheLine[] _lines;
    private readonly List<AlignedAddress> _invalidateQueue = [];
    private readonly Bus _bus;
    private readonly TraceLog _trace;

    internal Cache(int id, CacheGeometry geometry, Bus bus, Protocol protocol, bool usesInvalidateQueue, TraceLog trace)
    {
        Id = id;
        Protocol = protocol;
        Geometry = geometry;
        UsesInvalidateQueue = usesInvalidateQueue;
        _bus = bus;
        _trace = trace;
        _lines = Enumerable.Range(0, geometry.NumberOfLines).Select(_ => new CacheLine(geometry.LineSize)).ToArray();
        bus.Connect(this);
    }

    public int Id { get; }

    public CacheGeometry Geometry { get; }

    public Protocol Protocol { get; }

    public bool UsesInvalidateQueue { get; }

    public IReadOnlyList<CacheLine> Lines => _lines;

    /// <summary>Invalidations acknowledged on the bus but not yet applied, oldest first.</summary>
    public IReadOnlyList<AlignedAddress> InvalidateQueue => _invalidateQueue;

    public MesiState StateOf(MemoryAddress address) => StateOf(Geometry.Align(address));

    public MesiState StateOf(AlignedAddress line)
    {
        var slot = Slot(line);
        return slot.Tag == line ? slot.State : MesiState.Invalid;
    }

    public bool HasPendingInvalidation(AlignedAddress line) => _invalidateQueue.Contains(line);

    /// <summary>PrRd: copies bytes of one line into <paramref name="destination"/>.</summary>
    internal void Read(MemoryAddress address, Span<byte> destination)
    {
        var lineAddress = Geometry.Align(address);
        var offset = Geometry.OffsetOf(address);
        if (offset + destination.Length > Geometry.LineSize)
            throw new ArgumentOutOfRangeException(nameof(destination), "A cache read must stay within one line.");

        var line = Hit(lineAddress) ?? ReadMiss(lineAddress);
        line.Data.AsSpan(offset, destination.Length).CopyTo(destination);
    }

    /// <summary>PrWr: writes bytes into one line, gaining ownership first.</summary>
    internal void Write(MemoryAddress address, ReadOnlySpan<byte> source)
    {
        var lineAddress = Geometry.Align(address);
        var offset = Geometry.OffsetOf(address);
        if (offset + source.Length > Geometry.LineSize)
            throw new ArgumentOutOfRangeException(nameof(source), "A cache write must stay within one line.");

        // A queued invalidation means another cache already owns the line: our copy is dead.
        ApplyInvalidation(lineAddress);

        var line = Hit(lineAddress);
        if (line is null)
        {
            line = Evict(lineAddress);
            var result = _bus.Transact(this, BusOperation.BusRdX, lineAddress);
            Fill(line, lineAddress, result.Data!, MesiState.Modified);
        }
        else
        {
            switch (line.State)
            {
                case MesiState.Shared:
                    _bus.Transact(this, BusOperation.BusUpgr, lineAddress);
                    SetState(line, MesiState.Modified);
                    break;
                case MesiState.Exclusive:
                    SetState(line, MesiState.Modified);
                    break;
            }
        }

        source.CopyTo(line.Data.AsSpan(offset));
    }

    internal SnoopResponse Snoop(int initiator, BusOperation operation, AlignedAddress lineAddress)
    {
        var line = Hit(lineAddress);
        if (line is null || HasPendingInvalidation(lineAddress))
            return SnoopResponse.None;

        switch (operation, line.State)
        {
            case (BusOperation.BusRd, MesiState.Modified):
            {
                var data = line.Data.ToArray();
                SetState(line, MesiState.Shared);
                return new SnoopResponse(true, data, Dirty: true);
            }
            case (BusOperation.BusRd, MesiState.Exclusive):
                SetState(line, MesiState.Shared);
                return new SnoopResponse(true, line.Data.ToArray(), Dirty: false);
            case (BusOperation.BusRd, MesiState.Shared):
                return new SnoopResponse(true, line.Data.ToArray(), Dirty: false);

            case (BusOperation.BusRdX, MesiState.Modified):
            {
                var data = line.Data.ToArray();
                SetState(line, MesiState.Invalid);
                return new SnoopResponse(true, data, Dirty: true);
            }
            case (BusOperation.BusRdX, MesiState.Exclusive):
            {
                var data = line.Data.ToArray();
                SetState(line, MesiState.Invalid);
                return new SnoopResponse(true, data, Dirty: false);
            }
            case (BusOperation.BusRdX, MesiState.Shared):
            {
                var data = line.Data.ToArray();
                InvalidateOrQueue(line);
                return new SnoopResponse(true, data, Dirty: false);
            }

            case (BusOperation.BusUpgr, MesiState.Shared):
                InvalidateOrQueue(line);
                return new SnoopResponse(true, null, Dirty: false);

            default:
                throw new ProtocolViolationException(
                    $"Cache {Id} holds {lineAddress} in {line.State} while cache {initiator} issues {operation}.");
        }
    }

    /// <summary>Applies the oldest queued invalidation.</summary>
    internal void ApplyOldestInvalidation()
    {
        if (_invalidateQueue.Count > 0)
            ApplyInvalidation(_invalidateQueue[0]);
    }

    internal void ApplyAllInvalidations()
    {
        while (_invalidateQueue.Count > 0)
            ApplyInvalidation(_invalidateQueue[0]);
    }

    private void ApplyInvalidation(AlignedAddress lineAddress)
    {
        if (!_invalidateQueue.Remove(lineAddress)) return;
        _trace.Add(new InvalidationApplied(Id, lineAddress));
        var line = Slot(lineAddress);
        if (line.Tag == lineAddress)
            SetState(line, MesiState.Invalid);
    }

    private void InvalidateOrQueue(CacheLine line)
    {
        if (UsesInvalidateQueue)
        {
            _invalidateQueue.Add(line.Tag);
            _trace.Add(new InvalidationQueued(Id, line.Tag));
        }
        else
        {
            SetState(line, MesiState.Invalid);
        }
    }

    private CacheLine ReadMiss(AlignedAddress lineAddress)
    {
        var line = Evict(lineAddress);
        var result = _bus.Transact(this, BusOperation.BusRd, lineAddress);
        var exclusive = !result.Shared && Protocol == Protocol.Mesi;
        Fill(line, lineAddress, result.Data!, exclusive ? MesiState.Exclusive : MesiState.Shared);
        return line;
    }

    /// <summary>Frees the slot for <paramref name="incoming"/>. A Modified victim is written back; clean ones are dropped.</summary>
    private CacheLine Evict(AlignedAddress incoming)
    {
        var line = Slot(incoming);
        if (line.State == MesiState.Invalid || line.Tag == incoming) return line;

        // A victim with a queued invalidation is dead already; drop it and its queue entry.
        if (_invalidateQueue.Remove(line.Tag))
            _trace.Add(new InvalidationApplied(Id, line.Tag));
        else if (line.State == MesiState.Modified)
            _bus.Transact(this, BusOperation.Flush, line.Tag, line.Data.ToArray());

        SetState(line, MesiState.Invalid);
        return line;
    }

    private void Fill(CacheLine line, AlignedAddress lineAddress, byte[] data, MesiState state)
    {
        data.CopyTo(line.Data, 0);
        if (line.Tag != lineAddress)
        {
            line.Tag = lineAddress;
            line.State = MesiState.Invalid;
        }
        SetState(line, state);
    }

    private void SetState(CacheLine line, MesiState state)
    {
        if (line.State == state) return;
        _trace.Add(new LineStateChanged(Id, line.Tag, line.State, state));
        line.State = state;
    }

    private CacheLine? Hit(AlignedAddress lineAddress)
    {
        var line = Slot(lineAddress);
        return line.Tag == lineAddress && line.State != MesiState.Invalid ? line : null;
    }

    private CacheLine Slot(AlignedAddress lineAddress) => _lines[Geometry.IndexOf(lineAddress)];

    public override string ToString() => $"cache {Id}";
}
