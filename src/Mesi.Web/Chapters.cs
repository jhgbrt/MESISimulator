namespace Mesi.Web;

public sealed record Chapter(string Slug, string Title, string Blurb)
{
    public string Href => $"learn/{Slug}";
}

public static class Chapters
{
    public static IReadOnlyList<Chapter> All { get; } =
    [
        new("coherence", "Why caches need a protocol", "Private caches hold copies. Without rules, the copies drift apart."),
        new("states", "The four states", "Modified, Exclusive, Shared, Invalid: what each one promises."),
        new("transitions", "How lines change state", "Processor requests, bus requests, and the two transition tables."),
        new("walkthrough", "A worked example", "Step through the classic seven-step example and check every state."),
        new("exclusive", "Why Exclusive?", "MESI against MSI: the state that saves a bus transaction."),
        new("costs", "Evictions and sharing", "Write-backs, and why two counters in one line are slow."),
        new("ordering", "Store buffers and fences", "Where coherence ends and memory ordering begins."),
        new("beyond", "Beyond MESI", "MOESI, MESIF, directories, and further reading."),
    ];

    public static int IndexOf(string slug) => All.ToList().FindIndex(c => c.Slug == slug);
}
