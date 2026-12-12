using Guettor.Core.Library;

namespace Guettor.Core.Settings;

/// <summary>
/// Gives each category a key. The nine fullest get 1-9 the first time; every other category gets the
/// first free letter of its name. Keys already given are never moved, so muscle memory survives.
/// </summary>
public static class ShortcutAssigner
{
    /// <summary>Letters the sorter uses for its own commands.</summary>
    public static readonly IReadOnlySet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "B", "C", "G", "I", "M", "N", "O", "P", "R", "X",
    };

    public static Dictionary<string, string> Assign(IReadOnlyList<Category> categories,
        IReadOnlyDictionary<string, string> current)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = categories.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, key) in current)
        {
            if (names.Contains(name) && IsValidKey(key) && used.Add(key))
            {
                result[name] = key.ToUpperInvariant();
            }
        }

        bool firstRun = result.Count == 0;
        var todo = categories.Where(c => !result.ContainsKey(c.Name))
            .OrderByDescending(c => c.Count).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        foreach (var category in todo)
        {
            string? key = null;
            if (firstRun)
            {
                key = Enumerable.Range(1, 9).Select(d => d.ToString()).FirstOrDefault(d => !used.Contains(d));
            }

            key ??= CandidateLetters(category.Name).FirstOrDefault(l => !used.Contains(l) && !Reserved.Contains(l));
            key ??= Enumerable.Range(1, 9).Select(d => d.ToString()).FirstOrDefault(d => !used.Contains(d));
            key ??= Enumerable.Range('A', 26).Select(c => ((char)c).ToString())
                .FirstOrDefault(l => !used.Contains(l) && !Reserved.Contains(l));
            if (key is not null)
            {
                used.Add(key);
                result[category.Name] = key;
            }
        }

        return result;
    }

    public static bool IsValidKey(string key) =>
        key.Length == 1 && (char.IsAsciiDigit(key[0]) && key[0] != '0' || char.IsAsciiLetter(key[0]))
        && !Reserved.Contains(key);

    private static IEnumerable<string> CandidateLetters(string name) =>
        name.Normalize(System.Text.NormalizationForm.FormD)
            .Where(char.IsAsciiLetter)
            .Select(c => char.ToUpperInvariant(c).ToString())
            .Distinct();
}
