namespace Offload;

/// <summary>
/// A copy under its unfinished name, found in a day folder after the run that was making it is gone.
/// </summary>
/// <param name="ArchivePath">Relative to the archive folder.</param>
/// <param name="PictureIsThere">Whether the same folder holds a file under the finished name.</param>
/// <param name="NotRemoved">Null when it was removed, otherwise why it could not be.</param>
internal sealed record UnfinishedCopy(string ArchivePath, long Length, bool PictureIsThere, string? NotRemoved);

/// <summary>
/// Clears away what a run that was killed, or lost power or its archive drive, left half-made in the
/// day folders. Only for a run that has the archive to itself: another run's copy in the making looks
/// just the same.
/// </summary>
internal static class UnfinishedCopies
{
    /// <param name="allClear">False when a day folder could not be looked into or a copy could not be removed.</param>
    public static IReadOnlyList<UnfinishedCopy> Clear(string archive, out bool allClear)
    {
        var found = new List<UnfinishedCopy>();
        allClear = true;

        List<string> dayFolders;
        try
        {
            dayFolders = Directory.EnumerateDirectories(archive)
                .Where(folder => DayFolders.TryGetDay(Path.GetFileName(folder), out _))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (IsFileTrouble(e))
        {
            allClear = false;
            return found;
        }

        foreach (var dayFolder in dayFolders)
        {
            List<FileInfo> unfinished;
            try
            {
                unfinished = new DirectoryInfo(dayFolder)
                    .EnumerateFiles("*" + Archiver.PartialSuffix)
                    .Where(file => file.Name.EndsWith(Archiver.PartialSuffix, StringComparison.Ordinal))
                    .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                allClear = false;
                continue;
            }

            foreach (var file in unfinished)
            {
                string? notRemoved = null;
                long length = 0;
                try
                {
                    length = file.Length;
                    file.Delete();
                }
                catch (Exception e) when (IsFileTrouble(e))
                {
                    notRemoved = e.Message;
                    allClear = false;
                }

                found.Add(new UnfinishedCopy(
                    Path.GetRelativePath(archive, file.FullName), length,
                    File.Exists(file.FullName[..^Archiver.PartialSuffix.Length]), notRemoved));
            }
        }

        return found;
    }

    private static bool IsFileTrouble(Exception e) => e is IOException or UnauthorizedAccessException;
}
