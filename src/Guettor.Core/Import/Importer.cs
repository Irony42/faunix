using Guettor.Core.Naming;
using Guettor.Core.Sorting;

namespace Guettor.Core.Import;

public sealed record ImportProgress(int Done, int Total, long BytesDone, long BytesTotal, string? Current);

public sealed record ImportResult(IReadOnlyList<string> Imported, IReadOnlyList<(string Source, string Error)> Failed);

/// <summary>
/// Copies the planned videos into the inbox under their dated name. Each copy goes to a <c>.part</c> file
/// that is renamed only once complete and checked, so a card pulled out mid-copy never leaves a truncated
/// video that looks fine. The source keeps its last-write time on the copy.
/// </summary>
public sealed class Importer(IJournal journal)
{
    private const int BufferSize = 4 * 1024 * 1024;

    public async Task<ImportResult> RunAsync(IReadOnlyList<ImportItem> items, string inbox,
        IProgress<ImportProgress>? progress = null, CancellationToken cancel = default)
    {
        var todo = items.Where(i => i.State == ImportState.New).ToList();
        long total = todo.Sum(i => i.Size);
        long done = 0;
        var imported = new List<string>();
        var failed = new List<(string, string)>();
        Directory.CreateDirectory(inbox);

        for (int n = 0; n < todo.Count; n++)
        {
            cancel.ThrowIfCancellationRequested();
            var item = todo[n];
            progress?.Report(new ImportProgress(n, todo.Count, done, total, item.SourceName));
            string part = VideoName.FreePath(Path.Combine(inbox, item.TargetName + ".part"));
            try
            {
                long before = done;
                await CopyAsync(item.SourcePath, part, copied =>
                    progress?.Report(new ImportProgress(n, todo.Count, before + copied, total, item.SourceName)),
                    cancel);
                if (new FileInfo(part).Length != item.Size)
                {
                    throw new IOException("La copie n'a pas la taille de l'original.");
                }

                File.SetLastWriteTime(part, File.GetLastWriteTime(item.SourcePath));
                string target = VideoName.FreePath(Path.Combine(inbox, item.TargetName));
                File.Move(part, target);
                journal.Write("import", item.SourcePath, target);
                imported.Add(target);
                done += item.Size;
            }
            catch (OperationCanceledException)
            {
                TryDelete(part);
                throw;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                TryDelete(part);
                failed.Add((item.SourcePath, e.Message));
                done += item.Size;
            }
        }

        progress?.Report(new ImportProgress(todo.Count, todo.Count, total, total, null));
        return new ImportResult(imported, failed);
    }

    private static async Task CopyAsync(string source, string target, Action<long> onProgress, CancellationToken cancel)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read,
            BufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            BufferSize, FileOptions.Asynchronous);
        var buffer = new byte[BufferSize];
        long copied = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, cancel)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), cancel);
            copied += read;
            onProgress(copied);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // best effort: a stray .part is harmless and not a video
        }
    }
}
