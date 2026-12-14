using System.Globalization;
using System.Text.RegularExpressions;

namespace MESI_Simulator.Programs;

/// <summary>A parsed program: its instructions and the source they came from.</summary>
public sealed record AssembledProgram(string Source, IReadOnlyList<Instruction> Instructions)
{
    public static AssembledProgram Empty { get; } = new("", []);

    public string[] SourceLines => Source.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
}

public sealed record AssemblyError(int Line, string Message)
{
    public override string ToString() => $"line {Line}: {Message}";
}

public sealed class AssemblyException(IReadOnlyList<AssemblyError> errors)
    : Exception(string.Join("; ", errors))
{
    public IReadOnlyList<AssemblyError> Errors { get; } = errors;
}

/// <summary>
/// Parses the tutorial's small assembly language. One instruction per line; <c>;</c> or <c>#</c> starts a
/// comment; <c>name:</c> defines a label. Registers are <c>a</c>..<c>d</c>. Addresses are numbers
/// (<c>0x40</c>, <c>64</c>) or symbols defined by the scenario, optionally plus an offset (<c>[x+4]</c>).
/// <code>
///   ld  r, [addr]          load 32-bit value
///   st  r|n, [addr]        store 32-bit value
///   mov r, r|n
///   add r, r|n, r|n
///   jmp label
///   beq r, r|n, label      branch if equal
///   bne r, r|n, label      branch if not equal
///   fence [full|store|load]
/// </code>
/// </summary>
public static partial class Assembler
{
    public static AssembledProgram Assemble(string source, IReadOnlyDictionary<string, uint>? symbols = null)
    {
        symbols ??= new Dictionary<string, uint>();
        var errors = new List<AssemblyError>();
        var lines = source.Split('\n');
        var labels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var parsed = new List<(int Line, string Mnemonic, string[] Args)>();

        for (var i = 0; i < lines.Length; i++)
        {
            var text = StripComment(lines[i]).Trim();
            var lineNumber = i + 1;
            var labelMatch = LabelPattern().Match(text);
            if (labelMatch.Success)
            {
                var label = labelMatch.Groups[1].Value;
                if (!labels.TryAdd(label, parsed.Count))
                    errors.Add(new(lineNumber, $"label '{label}' is defined twice"));
                text = text[labelMatch.Length..].Trim();
            }
            if (text.Length == 0) continue;

            var space = text.IndexOfAny([' ', '\t']);
            var mnemonic = (space < 0 ? text : text[..space]).ToLowerInvariant();
            try
            {
                var args = space < 0 ? [] : SplitArguments(text[(space + 1)..]);
                parsed.Add((lineNumber, mnemonic, args));
            }
            catch (FormatException e)
            {
                errors.Add(new(lineNumber, e.Message));
            }
        }

        var instructions = new List<Instruction>();
        foreach (var (line, mnemonic, args) in parsed)
        {
            try
            {
                instructions.Add(Parse(line, mnemonic, args, symbols, labels));
            }
            catch (FormatException e)
            {
                errors.Add(new(line, e.Message));
            }
        }

        if (errors.Count > 0)
            throw new AssemblyException(errors.OrderBy(e => e.Line).ToList());
        return new AssembledProgram(source, instructions);
    }

    private static Instruction Parse(int line, string mnemonic, string[] args, IReadOnlyDictionary<string, uint> symbols, Dictionary<string, int> labels)
    {
        switch (mnemonic)
        {
            case "ld":
            case "load":
                Expect(args, 2, "ld r, [address]");
                return new LoadInstruction(line, ParseRegister(args[0]), ParseAddress(args[1], symbols));
            case "st":
            case "store":
                Expect(args, 2, "st r|n, [address]");
                return new StoreInstruction(line, ParseOperand(args[0]), ParseAddress(args[1], symbols));
            case "mov":
                Expect(args, 2, "mov r, r|n");
                return new MoveInstruction(line, ParseRegister(args[0]), ParseOperand(args[1]));
            case "add":
                Expect(args, 3, "add r, r|n, r|n");
                return new AddInstruction(line, ParseRegister(args[0]), ParseOperand(args[1]), ParseOperand(args[2]));
            case "jmp":
                Expect(args, 1, "jmp label");
                return new BranchInstruction(line, BranchCondition.Always, null, default, args[0], ResolveLabel(args[0], labels));
            case "beq":
            case "bne":
                Expect(args, 3, $"{mnemonic} r, r|n, label");
                return new BranchInstruction(line, mnemonic == "beq" ? BranchCondition.Equal : BranchCondition.NotEqual,
                    ParseRegister(args[0]), ParseOperand(args[1]), args[2], ResolveLabel(args[2], labels));
            case "fence":
                if (args.Length > 1) throw new FormatException("expected: fence [full|store|load]");
                var kind = args.Length == 0 ? "full" : args[0].ToLowerInvariant();
                return new FenceInstruction(line, kind switch
                {
                    "full" => FenceKind.Full,
                    "store" => FenceKind.Store,
                    "load" => FenceKind.Load,
                    _ => throw new FormatException($"unknown fence kind '{args[0]}' (use full, store or load)"),
                });
            default:
                throw new FormatException($"unknown instruction '{mnemonic}'");
        }
    }

    private static void Expect(string[] args, int count, string usage)
    {
        if (args.Length != count) throw new FormatException($"expected: {usage}");
    }

    private static Register ParseRegister(string text) => text.Trim().ToLowerInvariant() switch
    {
        "a" => Register.A,
        "b" => Register.B,
        "c" => Register.C,
        "d" => Register.D,
        _ => throw new FormatException($"'{text}' is not a register (use a, b, c or d)"),
    };

    private static Operand ParseOperand(string text)
    {
        text = text.Trim();
        return TryParseNumber(text, out var n) ? Operand.Of((int)n) : Operand.Of(ParseRegister(text));
    }

    private static MemoryAddress ParseAddress(string text, IReadOnlyDictionary<string, uint> symbols)
    {
        var match = AddressPattern().Match(text.Trim());
        if (!match.Success) throw new FormatException($"'{text}' is not an address; write it in brackets, like [0x40] or [x]");

        var baseText = match.Groups[1].Value;
        uint address;
        if (TryParseNumber(baseText, out var number)) address = (uint)number;
        else if (symbols.TryGetValue(baseText, out var symbol)) address = symbol;
        else throw new FormatException($"unknown symbol '{baseText}'");

        if (match.Groups[2].Success)
        {
            if (!TryParseNumber(match.Groups[3].Value, out var offset)) throw new FormatException($"bad offset in '{text}'");
            address = match.Groups[2].Value == "+" ? (uint)(address + offset) : (uint)(address - offset);
        }
        return new MemoryAddress(address);
    }

    private static int ResolveLabel(string label, Dictionary<string, int> labels) =>
        labels.TryGetValue(label.Trim(), out var target) ? target : throw new FormatException($"unknown label '{label}'");

    private static bool TryParseNumber(string text, out long value)
    {
        text = text.Trim();
        var negative = text.StartsWith('-');
        if (negative) text = text[1..];
        var ok = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.TryParse(text[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)
            : long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        if (negative) value = -value;
        return ok && value is >= int.MinValue and <= uint.MaxValue;
    }

    private static string StripComment(string line)
    {
        var index = line.IndexOfAny([';', '#']);
        return index < 0 ? line : line[..index];
    }

    private static string[] SplitArguments(string text) =>
        text.Split(',').Select(a => a.Trim()).ToArray() is var parts && parts.All(p => p.Length > 0)
            ? parts
            : throw new FormatException("empty argument");

    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*)\s*:")]
    private static partial Regex LabelPattern();

    [GeneratedRegex(@"^\[\s*([A-Za-z0-9_]+)\s*(?:([+-])\s*([A-Za-z0-9_]+))?\s*\]$")]
    private static partial Regex AddressPattern();
}
