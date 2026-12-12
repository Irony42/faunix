using Guettor.Core.Naming;

namespace Guettor.Core.Sorting;

public interface IRecycleBin
{
    /// <summary>Sends the file to the Windows recycle bin (never a permanent delete).</summary>
    void Recycle(string path);
}

public enum SortAction
{
    Move,
    Trash,
}

/// <summary>A done action that can still be undone.</summary>
public sealed record SortStep(SortAction Action, string OriginalPath, string CurrentPath);

/// <summary>
/// Moves videos into category folders and sends empty ones to the recycle bin, with an undo stack.
/// <para>
/// Trashing is deferred: the file stays in place, marked as pending, until it falls out of the undo
/// window or <see cref="Commit"/> runs (on exit). So undoing a trash never needs the recycle bin, and a
/// crash leaves the video where it was rather than half deleted.
/// </para>
/// </summary>
public sealed class Sorter(IRecycleBin recycleBin, IJournal journal, int undoDepth = 30)
{
    private readonly LinkedList<SortStep> undo = new();
    private readonly HashSet<string> pendingTrash = new(StringComparer.OrdinalIgnoreCase);

    public int UndoCount => undo.Count;
    public SortStep? LastStep => undo.Last?.Value;

    public bool IsPendingTrash(string path) => pendingTrash.Contains(path);

    /// <summary>Moves <paramref name="file"/> into <paramref name="targetFolder"/>; returns its new path.</summary>
    public string Move(string file, string targetFolder)
    {
        if (pendingTrash.Contains(file))
        {
            throw new InvalidOperationException("La vidéo est déjà partie à la corbeille.");
        }

        Directory.CreateDirectory(targetFolder);
        string target = VideoName.FreePath(Path.Combine(targetFolder, Path.GetFileName(file)));
        File.Move(file, target);
        journal.Write("move", file, target);
        Push(new SortStep(SortAction.Move, file, target));
        return target;
    }

    public void Trash(string file)
    {
        if (!File.Exists(file))
        {
            throw new FileNotFoundException("Vidéo introuvable.", file);
        }

        if (pendingTrash.Add(file))
        {
            Push(new SortStep(SortAction.Trash, file, file));
        }
    }

    /// <summary>Undoes the last action; returns it (with the path the file is back at), or null.</summary>
    public SortStep? Undo()
    {
        if (undo.Last is not { } node)
        {
            return null;
        }

        undo.RemoveLast();
        var step = node.Value;
        if (step.Action == SortAction.Trash)
        {
            pendingTrash.Remove(step.CurrentPath);
            return step;
        }

        string back = VideoName.FreePath(step.OriginalPath);
        Directory.CreateDirectory(Path.GetDirectoryName(back)!);
        File.Move(step.CurrentPath, back);
        journal.Write("undo-move", step.CurrentPath, back);
        return step with { CurrentPath = back };
    }

    /// <summary>Sends every pending trash to the recycle bin. Returns the files that could not be.</summary>
    public IReadOnlyList<string> Commit()
    {
        var failed = new List<string>();
        foreach (string file in pendingTrash.ToList())
        {
            if (!RecycleNow(file))
            {
                failed.Add(file);
            }
        }

        undo.Clear();
        return failed;
    }

    private void Push(SortStep step)
    {
        undo.AddLast(step);
        while (undo.Count > undoDepth)
        {
            var oldest = undo.First!.Value;
            undo.RemoveFirst();
            if (oldest.Action == SortAction.Trash)
            {
                RecycleNow(oldest.CurrentPath);
            }
        }
    }

    private bool RecycleNow(string file)
    {
        pendingTrash.Remove(file);
        if (!File.Exists(file))
        {
            return true;
        }

        try
        {
            recycleBin.Recycle(file);
            journal.Write("recycle", file);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            journal.Write("recycle-failed", file, e.Message);
            return false;
        }
    }
}
