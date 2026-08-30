using System.Text;

namespace MaterialSteam.Steam.Infrastructure;

internal static class SteamFileReader
{
    public static async Task<string> ReadAllTextAsync(
        string path,
        CancellationToken cancellationToken,
        int attempts = 3)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(attempts, 1);

        IOException? lastException = null;
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 16 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (IOException exception) when (attempt < attempts)
            {
                lastException = exception;
                await Task.Delay(TimeSpan.FromMilliseconds(40 * attempt), cancellationToken).ConfigureAwait(false);
            }
        }

        throw lastException ?? new IOException($"Unable to read '{path}'.");
    }
}
