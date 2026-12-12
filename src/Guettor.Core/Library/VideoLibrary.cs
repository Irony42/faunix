namespace Guettor.Core.Library;

/// <summary>A folder of the root: one animal (or anything the user sorts into).</summary>
public sealed record Category(string Name, string Path, int Count);

/// <summary>
/// The root folder (e.g. <c>D:\Camera chasse</c>): its sub-folders are the categories, except the inbox
/// (<c>A trier</c>), the export folder and hidden or dot folders. A folder created in Windows Explorer
/// shows up as a category on the next refresh.
/// </summary>
public sealed class VideoLibrary(string root, string inboxName = VideoLibrary.DefaultInbox,
    string exportName = VideoLibrary.DefaultExport)
{
    public const string DefaultInbox = "A trier";
    public const string DefaultExport = "Export";

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".avi", ".mp4", ".mov",
    };

    public string Root { get; } = root;
    public string InboxPath => Path.Combine(Root, inboxName);
    public string ExportPath => Path.Combine(Root, exportName);
    public string InboxName => inboxName;
    public string ExportName => exportName;

    public static bool IsVideo(string path) => VideoExtensions.Contains(Path.GetExtension(path));

    public bool IsCategoryFolder(DirectoryInfo dir) =>
        !dir.Name.StartsWith('.')
        && !dir.Attributes.HasFlag(FileAttributes.Hidden)
        && !dir.Attributes.HasFlag(FileAttributes.System)
        && !string.Equals(dir.Name, inboxName, StringComparison.OrdinalIgnoreCase)
        && !string.Equals(dir.Name, exportName, StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<Category> Categories()
    {
        if (!Directory.Exists(Root))
        {
            return [];
        }

        return new DirectoryInfo(Root).EnumerateDirectories()
            .Where(IsCategoryFolder)
            .Select(d => new Category(d.Name, d.FullName, Videos(d.FullName).Count))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>The videos directly in <paramref name="folder"/>, by name.</summary>
    public static IReadOnlyList<string> Videos(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return Directory.EnumerateFiles(folder)
            .Where(IsVideo)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Every video of the root, the inbox and the categories (not the export folder).</summary>
    public IEnumerable<string> AllVideos()
    {
        foreach (string f in Videos(Root))
        {
            yield return f;
        }

        foreach (string f in Videos(InboxPath))
        {
            yield return f;
        }

        foreach (var c in Categories())
        {
            foreach (string f in Videos(c.Path))
            {
                yield return f;
            }
        }
    }
}
