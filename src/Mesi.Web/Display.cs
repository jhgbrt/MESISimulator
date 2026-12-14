using MESI_Simulator;
using MESI_Simulator.Scenarios;

namespace Mesi.Web;

/// <summary>Turns model values into the names a reader sees: symbols instead of raw addresses where possible.</summary>
public static class Display
{
    public static string Address(Scenario scenario, MemoryAddress address) =>
        scenario.Symbols.FirstOrDefault(s => s.Value == address.Value).Key ?? address.ToString();

    public static string Line(Scenario scenario, CacheGeometry geometry, AlignedAddress line)
    {
        var names = scenario.Symbols
            .Where(s => s.Value >= line.Value && s.Value < line.Value + (uint)geometry.LineSize)
            .OrderBy(s => s.Value)
            .Select(s => s.Key)
            .ToList();
        return names.Count switch
        {
            0 => line.ToString(),
            _ when names.Count == 1 && scenario.Symbols[names[0]] == line.Value => names[0],
            _ => $"{line} ({string.Join(", ", names)})",
        };
    }

    public static string Words(ReadOnlyMemory<byte> bytes)
    {
        var span = bytes.Span;
        var words = new List<string>();
        for (var i = 0; i + 4 <= span.Length; i += 4)
            words.Add(BitConverter.ToInt32(span.Slice(i, 4)).ToString());
        return string.Join(" ", words);
    }

    public static string StateName(MesiState state) => state.ToString();

    public static string Describe(Actor actor, ScenarioSession session) => actor.Kind switch
    {
        ActorKind.Program => session.Executions[actor.Cpu]?.Next is { } next
            ? $"CPU {actor.Cpu}: {SourceText(session.Executions[actor.Cpu]!.Program, next.SourceLine)}"
            : $"CPU {actor.Cpu}: next operation",
        ActorKind.DrainStoreBuffer => $"CPU {actor.Cpu}: drain store buffer",
        _ => $"CPU {actor.Cpu}: apply invalidation",
    };

    public static string SourceText(MESI_Simulator.Programs.AssembledProgram program, int sourceLine)
    {
        var lines = program.SourceLines;
        if (sourceLine < 1 || sourceLine > lines.Length) return "";
        var text = lines[sourceLine - 1];
        var comment = text.IndexOfAny([';', '#']);
        if (comment >= 0) text = text[..comment];
        var colon = text.IndexOf(':');
        if (colon >= 0) text = text[(colon + 1)..];
        return text.Trim();
    }
}
