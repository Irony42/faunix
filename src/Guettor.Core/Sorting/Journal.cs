using System.Text.Json;
using System.Text.Json.Serialization;

namespace Guettor.Core.Sorting;

/// <summary>One line of the journal: every file operation Guettor makes, so nothing is ever lost track of.</summary>
public sealed record JournalEntry(DateTime At, string Action, string From, string? To);

public interface IJournal
{
    void Write(string action, string from, string? to = null);
}

/// <summary>Appends JSON lines to a file (e.g. <c>%LOCALAPPDATA%\Guettor\journal.jsonl</c>).</summary>
public sealed class JsonlJournal(string path) : IJournal
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Lock gate = new();

    public void Write(string action, string from, string? to = null)
    {
        string line = JsonSerializer.Serialize(new JournalEntry(DateTime.Now, action, from, to), Options);
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, line + Environment.NewLine);
        }
    }
}

public sealed class NullJournal : IJournal
{
    public static readonly NullJournal Instance = new();

    public void Write(string action, string from, string? to = null)
    {
    }
}
