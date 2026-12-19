using System.IO;

namespace Snappy;

/// <summary>Appends errors to %AppData%\Snappy\snappy.log.</summary>
internal static class Log
{
    static readonly string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Snappy", "snappy.log");

    public static void Error(string context, Exception exception)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Keep the log from growing forever: past 1 MB it becomes snappy.log.old and a new one starts.
            if (new FileInfo(FilePath) is { Exists: true, Length: > 1024 * 1024 })
                File.Move(FilePath, FilePath + ".old", overwrite: true);
            File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}: {exception}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never take the app down.
        }
    }
}
