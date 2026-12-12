namespace Guettor.Core.Tests;

/// <summary>A throw-away folder for file tests.</summary>
public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "guettor-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Sub(params string[] parts)
    {
        string p = System.IO.Path.Combine([Path, .. parts]);
        Directory.CreateDirectory(p);
        return p;
    }

    /// <summary>Writes a fake video: a fixture header followed by padding (so sizes differ per file).</summary>
    public string Video(string folder, string name, string? fixture = null, int padding = 1000)
    {
        Directory.CreateDirectory(folder);
        string path = System.IO.Path.Combine(folder, name);
        byte[] head = fixture is null ? [] : Fixtures.Bytes(fixture);
        File.WriteAllBytes(path, [.. head, .. new byte[padding]]);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

public static class Fixtures
{
    public const string Night2022 = "night-2022.bin";
    public const string AfterMidnight2024 = "after-midnight-2024.bin";
    public const string Dst2024 = "dst-2024.bin";
    public const string NoVendorChunk = "no-vendor-chunk.bin";

    public static byte[] Bytes(string name) =>
        File.ReadAllBytes(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
