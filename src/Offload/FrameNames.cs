namespace Offload;

/// <summary>
/// The pictures and clips one day folder holds itself, or has on record as having held, by the name
/// they go by without their extension: everything called IMG_0001, whatever kind of file it is.
/// </summary>
internal sealed class FrameNames
{
    private readonly Dictionary<string, HashSet<string>> _byFrame = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="onRecord">The names in the day folder's checksum list.</param>
    public FrameNames(string dayFolder, IEnumerable<string> onRecord)
    {
        try
        {
            foreach (var path in Directory.EnumerateFiles(dayFolder))
                Add(Path.GetFileName(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A day folder that is not there yet holds nothing; one that cannot be opened fails at its first file.
        }

        // The list names files in folders inside the day folder with their folder; those are not beside anything.
        foreach (var name in onRecord.Where(name => !name.Contains('/')))
            Add(name);
    }

    public void Add(string name)
    {
        if (!FileKinds.IsMedia(Path.GetExtension(name)))
            return;

        var frame = Path.GetFileNameWithoutExtension(name);
        if (!_byFrame.TryGetValue(frame, out var names))
            _byFrame[frame] = names = new HashSet<string>(StringComparer.Ordinal);
        names.Add(name);
    }

    /// <summary>The file names that go by this frame name.</summary>
    public IReadOnlyCollection<string> Of(string frame) =>
        _byFrame.TryGetValue(frame, out var names) ? names : Array.Empty<string>();
}
