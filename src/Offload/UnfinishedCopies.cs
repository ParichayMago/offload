namespace Offload;

/// <summary>
/// A copy under its unfinished name, found in a day folder after the run that was making it is gone.
/// </summary>
/// <param name="ArchivePath">Relative to the archive folder.</param>
/// <param name="NotRemoved">Null when it was removed, otherwise why it could not be.</param>
internal sealed record UnfinishedCopy(string ArchivePath, long Length, string? NotRemoved);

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

                found.Add(new UnfinishedCopy(Path.GetRelativePath(archive, file.FullName), length, notRemoved));
            }
        }

        return found;
    }

    /// <summary>
    /// The files those copies were to become that are not in the archive under their finished names.
    /// Asked at the end of a run, because the run itself may be what brings them in.
    /// </summary>
    /// <returns>Paths relative to the archive folder.</returns>
    public static IReadOnlyList<string> StillMissing(string archive, IReadOnlyList<UnfinishedCopy> copies) =>
        copies
            .Select(copy => copy.ArchivePath[..^Archiver.PartialSuffix.Length])
            .Where(finished => !File.Exists(Path.Combine(archive, finished)))
            .ToList();

    private static bool IsFileTrouble(Exception e) => e is IOException or UnauthorizedAccessException;
}
