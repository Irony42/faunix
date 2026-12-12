namespace Guettor.Core.Library;

public static class FileState
{
    /// <summary>
    /// False while another program still writes the file (a copy in progress): opening it while
    /// refusing other writers fails then.
    /// </summary>
    public static bool IsComplete(string path)
    {
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
