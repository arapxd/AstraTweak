using System.IO;
using System.Text;

namespace AstraTweak.Services;

/// <summary>Small local log under %LOCALAPPDATA%\AstraTweak\logs. Capped so it never grows without bound.</summary>
public static class AppLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();

    public static string Directory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstraTweak", "logs");

    public static string FilePath => Path.Combine(Directory, "app.log");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > MaxBytes)
                {
                    var old = Path.Combine(Directory, "app.old.log");
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(FilePath, old);
                }
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";
                File.AppendAllText(FilePath, line, new UTF8Encoding(false));
            }
        }
        catch
        {
            // logging must never crash the app
        }
    }
}
