using System.Globalization;

namespace Offload;

/// <summary>
/// What an archive remembers about itself, in offload-settings.txt at its top. The start of the shooting
/// day lives here and not on the command line, because a card copied with one start of day and run again
/// with another ends up in two day folders.
/// </summary>
internal static class ArchiveSettings
{
    public const string FileName = "offload-settings.txt";

    private const string DayStartsKey = "day-starts";

    public static string PathIn(string archive) => Path.Combine(archive, FileName);

    /// <returns>The archive's start of day, or null when it has none on record yet.</returns>
    /// <exception cref="InvalidDataException">The file is there but its time cannot be understood.</exception>
    public static TimeSpan? ReadDayStarts(string archive)
    {
        var path = PathIn(archive);
        if (!File.Exists(path))
            return null;

        foreach (var line in File.ReadLines(path))
        {
            var parts = line.Split(new[] { ' ', '\t', '=' }, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0 || parts[0] != DayStartsKey)
                continue;

            if (parts.Length == 2 && TryParseTimeOfDay(parts[1].TrimStart('=', ' ', '\t'), out var dayStarts))
                return dayStarts;

            throw new InvalidDataException($"The {DayStartsKey} line in {path} needs a time of day such as 04:00.");
        }

        return null;
    }

    public static void SaveDayStarts(string archive, TimeSpan dayStarts) =>
        File.WriteAllText(
            PathIn(archive),
            "# Settings of this offload archive.\n" +
            "# day-starts is the time of day at which a new shooting day begins. Changing it does not move\n" +
            "# pictures that are already archived.\n" +
            $"{DayStartsKey} {TimeOfDay(dayStarts)}\n");

    /// <summary>Whether offload has put pictures here before.</summary>
    public static bool HasDayFolders(string archive) =>
        Directory.EnumerateDirectories(archive).Any(folder => DateOnly.TryParseExact(
            Path.GetFileName(folder), Archiver.DayFolderFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _));

    public static bool TryParseTimeOfDay(string text, out TimeSpan time)
    {
        var parsed = TimeOnly.TryParseExact(text, "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var timeOnly);
        time = timeOnly.ToTimeSpan();
        return parsed;
    }

    public static string TimeOfDay(TimeSpan time) => time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
}
