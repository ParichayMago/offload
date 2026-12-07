namespace Offload;

/// <summary>
/// The files in the folders inside one day folder, at any depth. Pictures end up there when a card's
/// whole 100CANON folder is dragged into the day folder by hand, or when a day is sorted into folders
/// after it was copied.
/// </summary>
internal sealed class InnerFolders
{
    private readonly Dictionary<string, List<(string Path, long Length)>> _byName = new(StringComparer.OrdinalIgnoreCase);

    public InnerFolders(string dayFolder)
    {
        Visit(new DirectoryInfo(dayFolder), isDayFolder: true);

        foreach (var files in _byName.Values)
            files.Sort((a, b) => StringComparer.Ordinal.Compare(a.Path, b.Path));
    }

    /// <summary>The full paths of the files inside that have this name and size.</summary>
    public IEnumerable<string> Find(string name, long length) =>
        _byName.TryGetValue(name, out var files)
            ? files.Where(f => f.Length == length).Select(f => f.Path)
            : Array.Empty<string>();

    private void Visit(DirectoryInfo folder, bool isDayFolder)
    {
        List<FileSystemInfo> entries;
        try
        {
            entries = folder.EnumerateFileSystemInfos().ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A folder that is not there or cannot be opened holds nothing that could be compared.
            return;
        }

        foreach (var entry in entries)
        {
            // A linked folder could lead back into itself, so links are not followed.
            if (entry is DirectoryInfo inner && inner.LinkTarget is null)
                Visit(inner, isDayFolder: false);
            else if (entry is FileInfo file && !isDayFolder)
                Add(file);
        }
    }

    private void Add(FileInfo file)
    {
        long length;
        try
        {
            length = file.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (!_byName.TryGetValue(file.Name, out var files))
            _byName[file.Name] = files = new List<(string, long)>();
        files.Add((file.FullName, length));
    }
}
