using System.Globalization;

namespace Offload;

/// <summary>
/// Which folder of the archive belongs to which shooting day. A folder is a day's folder when its name
/// starts with the date, so "2026-06-13 Hartley wedding" is the folder for 13 June just as a bare
/// "2026-06-13" is. A day without a folder gets a bare one.
/// </summary>
internal sealed class DayFolders
{
    private const string DateFormat = "yyyy-MM-dd";

    private readonly Dictionary<DateOnly, List<string>> _names = new();

    private DayFolders()
    {
    }

    /// <summary>Reads the folders the archive has now.</summary>
    public static DayFolders Read(string archive)
    {
        var folders = new DayFolders();
        foreach (var path in Directory.EnumerateDirectories(archive))
        {
            var name = Path.GetFileName(path);
            if (!TryGetDay(name, out var day))
                continue;

            if (!folders._names.TryGetValue(day, out var names))
                folders._names[day] = names = new List<string>();
            names.Add(name);
        }

        foreach (var names in folders._names.Values)
            names.Sort(StringComparer.OrdinalIgnoreCase);
        return folders;
    }

    public static bool TryGetDay(string folderName, out DateOnly day)
    {
        day = default;
        var length = DateFormat.Length;

        // "2026-06-130" is not 13 June.
        return folderName.Length >= length
            && (folderName.Length == length || !char.IsAsciiDigit(folderName[length]))
            && DateOnly.TryParseExact(folderName[..length], DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
    }

    /// <summary>The names of the folders the archive has for a day: normally none or one.</summary>
    public IReadOnlyList<string> Existing(DateOnly day) =>
        _names.TryGetValue(day, out var names) ? names : Array.Empty<string>();

    /// <summary>The name of the folder a day's pictures go into.</summary>
    public string NameFor(DateOnly day) =>
        Existing(day) is [var only] ? only : day.ToString(DateFormat, CultureInfo.InvariantCulture);
}
