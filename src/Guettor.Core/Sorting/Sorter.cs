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

    /// <summary>A deferred trash that the recycle bin refused (file, reason). The file stayed in place.</summary>
    public event Action<string, string>? RecycleFailed;

    public int UndoCount => undo.Count;
    public SortStep? LastStep => undo.Last?.Value;

    public bool IsPendingTrash(string path) => pendingTrash.Contains(path);

    /// <summary>
    /// Moves <paramref name="file"/> into <paramref name="targetFolder"/>; returns its new path. Moving a
    /// file to the folder it is already in does nothing.
    /// </summary>
    public string Move(string file, string targetFolder)
    {
        if (pendingTrash.Contains(file))
        {
            throw new InvalidOperationException("La vidéo est déjà partie à la corbeille.");
        }

        if (string.Equals(Path.GetFullPath(Path.GetDirectoryName(file)!).TrimEnd('\\'),
                Path.GetFullPath(targetFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            return file;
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

    /// <summary>
    /// Undoes the last action; returns it (with the path the file is back at), or null when there is none.
    /// A file locked by another program throws <see cref="IOException"/> and the step stays, so the user
    /// can retry; a file that vanished meanwhile drops the step and throws <see cref="FileNotFoundException"/>.
    /// </summary>
    public SortStep? Undo()
    {
        if (undo.Last is not { } node)
        {
            return null;
        }

        var step = node.Value;
        if (step.Action == SortAction.Trash)
        {
            undo.RemoveLast();
            pendingTrash.Remove(step.CurrentPath);
            return step;
        }

        if (!File.Exists(step.CurrentPath))
        {
            undo.RemoveLast();
            throw new FileNotFoundException("La vidéo n'est plus là : impossible d'annuler.", step.CurrentPath);
        }

        string back = VideoName.FreePath(step.OriginalPath);
        Directory.CreateDirectory(Path.GetDirectoryName(back)!);
        File.Move(step.CurrentPath, back);
        undo.RemoveLast();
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
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            journal.Write("recycle-failed", file, e.Message);
            RecycleFailed?.Invoke(file, e.Message);
            return false;
        }
    }
}
