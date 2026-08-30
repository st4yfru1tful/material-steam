using System.Runtime.CompilerServices;

namespace MaterialSteam.Tests.Steam;

internal static class TestFixture
{
    public static string Read(string name, [CallerFilePath] string callerFile = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(callerFile)!, "Fixtures", name));

    public static string EscapePath(string path) => path.Replace("\\", "\\\\", StringComparison.Ordinal);
}

internal sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory()
    {
        DirectoryPath = Path.Combine(Path.GetTempPath(), "MaterialSteam.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
    }

    public string DirectoryPath { get; }

    public string GetPath(params string[] segments) =>
        segments.Aggregate(DirectoryPath, Path.Combine);

    public void Dispose()
    {
        try
        {
            Directory.Delete(DirectoryPath, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
