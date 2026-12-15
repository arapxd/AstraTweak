using System.IO;

namespace AstraTweak.Services;

public readonly record struct CleanupResult(int Files, long Bytes);

/// <summary>Deletes files older than a cutoff below one folder; never follows junctions/symlinks.</summary>
public static class TempCleaner
{
    public static string TempRoot => Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);

    public static CleanupResult Measure(string root, TimeSpan minAge) => Walk(root, minAge, delete: false);

    public static CleanupResult Clean(string root, TimeSpan minAge) => Walk(root, minAge, delete: true);

    private static CleanupResult Walk(string root, TimeSpan minAge, bool delete)
    {
        var cutoff = DateTime.UtcNow - minAge;
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        var files = 0;
        long bytes = 0;

        if (!Directory.Exists(rootFull)) return new CleanupResult(0, 0);

        void Visit(string dir, DateTime? dirStamp)
        {
            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(dir).EnumerateFileSystemInfos();
            }
            catch
            {
                return;
            }

            try
            {
                foreach (var info in entries)
                {
                    try
                    {
                        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                        if (info.LastWriteTimeUtc > cutoff) continue;

                        var full = info.FullName;
                        if (full.Contains(@"\.net\", StringComparison.OrdinalIgnoreCase) ||
                            full.Contains("AstraTweak", StringComparison.OrdinalIgnoreCase)) continue;

                        if (info is DirectoryInfo sub)
                        {
                            Visit(sub.FullName, sub.LastWriteTimeUtc);
                        }
                        else if (info is FileInfo file)
                        {
                            var length = file.Length;
                            if (delete) file.Delete();
                            files++;
                            bytes += length;
                        }
                    }
                    catch
                    {
                        // locked or vanished entry: leave it for next time
                    }
                }
            }
            catch
            {
                // enumeration hiccup: keep what we already counted
            }

            if (delete && dir != rootFull && dirStamp is { } stamp && stamp <= cutoff)
            {
                try
                {
                    if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
                }
                catch
                {
                    // not empty or in use
                }
            }
        }

        Visit(rootFull, null);
        return new CleanupResult(files, bytes);
    }
}
