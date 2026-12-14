using System.Buffers.Binary;

namespace MESI_Simulator;

/// <summary>
/// A CPU core: registers, a private cache and an optional store buffer. Memory operations are async
/// because each one waits for the simulator to give this processor a turn; call them only from the
/// program running on this processor (see <see cref="Simulator.Start"/>).
/// </summary>
public sealed class Processor
{
    private readonly int[] _registers = new int[Enum.GetValues<Register>().Length];
    private readonly List<StoreBufferEntry> _storeBuffer = [];
    private readonly Simulator _simulator;
    private readonly TraceLog _trace;

    internal Processor(int id, Cache cache, StoreBufferMode storeBufferMode, Simulator simulator, TraceLog trace)
    {
        Id = id;
        Cache = cache;
        StoreBufferMode = storeBufferMode;
        _simulator = simulator;
        _trace = trace;
    }

    public int Id { get; }

    public Cache Cache { get; }

    public StoreBufferMode StoreBufferMode { get; }

    /// <summary>Pending stores, oldest first.</summary>
    public IReadOnlyList<StoreBufferEntry> StoreBuffer => _storeBuffer;

    public int GetRegisterValue(Register register) => _registers[(int)register];

    public void SetRegisterValue(Register register, int value) => _registers[(int)register] = value;

    public void Add(Register left, Register right, Register result) =>
        _registers[(int)result] = _registers[(int)left] + _registers[(int)right];

    /// <summary>Loads the 32-bit little-endian value at <paramref name="address"/> into <paramref name="register"/>.</summary>
    public async Task Load(MemoryAddress address, Register register)
    {
        await _simulator.WaitForTurn(Id).ConfigureAwait(false);
        CheckAddress(address, sizeof(int));
        var bytes = ReadBytes(address, sizeof(int));
        var value = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        _registers[(int)register] = value;
        _trace.Add(new Loaded(Id, address, register, value));
    }

    /// <summary>Stores <paramref name="register"/> as a 32-bit little-endian value at <paramref name="address"/>.</summary>
    public Task Store(Register register, MemoryAddress address) => Store(address, register, null);

    /// <summary>Stores the constant <paramref name="value"/> as a 32-bit little-endian value at <paramref name="address"/>.</summary>
    public Task StoreValue(int value, MemoryAddress address) => Store(address, null, value);

    private async Task Store(MemoryAddress address, Register? register, int? constant)
    {
        await _simulator.WaitForTurn(Id).ConfigureAwait(false);
        CheckAddress(address, sizeof(int));
        var value = register is { } r ? _registers[(int)r] : constant!.Value;
        var bytes = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        _trace.Add(new Stored(Id, address, register, value));
        foreach (var (chunkAddress, start, length) in Cache.Geometry.SplitByLine(address, bytes.Length))
            StoreChunk(chunkAddress, bytes.AsSpan(start, length).ToArray());
    }

    public async Task Fence(FenceKind kind = FenceKind.Full)
    {
        await _simulator.WaitForTurn(Id).ConfigureAwait(false);
        _trace.Add(new FenceExecuted(Id, kind));
        if (kind.HasFlag(FenceKind.Store))
            while (_storeBuffer.Count > 0)
                DrainOne();
        if (kind.HasFlag(FenceKind.Load))
            Cache.ApplyAllInvalidations();
    }

    /// <summary>Writes the oldest buffered store to the cache.</summary>
    internal void DrainOne()
    {
        var entry = _storeBuffer[0];
        _storeBuffer.RemoveAt(0);
        _trace.Add(new StoreDrained(Id, entry));
        Cache.Write(entry.Address, entry.Data);
    }

    /// <summary>Rejects a bad address before it can reach the store buffer or evict a cache line.</summary>
    private void CheckAddress(MemoryAddress address, int length)
    {
        if (address.Value + (ulong)length > (ulong)_simulator.Memory.Size)
            throw new ArgumentOutOfRangeException(nameof(address), $"{address}+{length} is outside memory (size {_simulator.Memory.Size}).");
    }

    private byte[] ReadBytes(MemoryAddress address, int length)
    {
        var result = new byte[length];
        foreach (var (chunkAddress, start, chunkLength) in Cache.Geometry.SplitByLine(address, length))
        {
            var chunk = result.AsSpan(start, chunkLength);
            if (!FullyForwarded(chunkAddress, chunkLength))
                Cache.Read(chunkAddress, chunk);
            Forward(chunkAddress, chunk);
        }
        return result;
    }

    private bool FullyForwarded(MemoryAddress address, int length)
    {
        for (var i = 0; i < length; i++)
            if (!_storeBuffer.Any(e => e.Covers(address.Offset(i))))
                return false;
        return true;
    }

    /// <summary>Store-to-load forwarding: the newest buffered store to each byte wins.</summary>
    private void Forward(MemoryAddress address, Span<byte> destination)
    {
        foreach (var entry in _storeBuffer)
            for (var i = 0; i < destination.Length; i++)
            {
                var a = address.Offset(i);
                if (entry.Covers(a))
                    destination[i] = entry.Data[a.Value - entry.Address.Value];
            }
    }

    private void StoreChunk(MemoryAddress address, byte[] data)
    {
        var line = Cache.Geometry.Align(address);
        var direct = StoreBufferMode switch
        {
            StoreBufferMode.None => true,
            StoreBufferMode.Fifo => false,
            StoreBufferMode.Unordered =>
                Cache.StateOf(line) is MesiState.Exclusive or MesiState.Modified
                && !_storeBuffer.Any(e => Cache.Geometry.Align(e.Address) == line),
            _ => throw new ArgumentOutOfRangeException(nameof(StoreBufferMode)),
        };

        if (direct)
        {
            Cache.Write(address, data);
        }
        else
        {
            var entry = new StoreBufferEntry(address, data);
            _storeBuffer.Add(entry);
            _trace.Add(new StoreBuffered(Id, entry));
        }
    }

    public override string ToString() => $"CPU {Id}";
}
