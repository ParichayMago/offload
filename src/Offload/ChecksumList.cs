namespace Offload;

/// <summary>
/// The checksums.sha256 file of one day folder: the SHA-256 of every file as it was when it was copied
/// from a card. It is what later tells a file that has changed from a different picture with the same
/// name. The format is that of the sha256sum tool, so "sha256sum -c checksums.sha256" checks a folder.
/// </summary>
internal sealed class ChecksumList
{
    public const string FileName = "checksums.sha256";

    private const int HexLength = 64;

    private readonly string _path;
    private readonly Dictionary<string, byte[]> _byName = new(StringComparer.Ordinal);

    public ChecksumList(string dayFolder)
    {
        _path = Path.Combine(dayFolder, FileName);
        if (!File.Exists(_path))
            return;

        foreach (var line in File.ReadLines(_path))
        {
            // "<64 hex digits><space><space or *><name>"; a later line for the same name replaces an earlier one.
            if (line.Length <= HexLength + 2 || line[HexLength] != ' ')
                continue;

            try
            {
                _byName[line[(HexLength + 2)..]] = Convert.FromHexString(line.AsSpan(0, HexLength));
            }
            catch (FormatException)
            {
                // A line cut short by a crash; the file it was for is simply treated as not yet recorded.
            }
        }
    }

    /// <summary>Every name on record, as written in the list.</summary>
    public IEnumerable<string> Names => _byName.Keys;

    public byte[]? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>The names under which this exact content has been recorded.</summary>
    public IEnumerable<string> NamesOf(byte[] hash) =>
        _byName.Where(entry => entry.Value.AsSpan().SequenceEqual(hash)).Select(entry => entry.Key);

    public void Record(string name, byte[] hash)
    {
        // sha256sum escapes these two characters; no camera uses them, so such names just go unrecorded.
        if (name.Contains('\n') || name.Contains('\\'))
            return;

        if (_byName.TryGetValue(name, out var already) && already.AsSpan().SequenceEqual(hash))
            return;

        File.AppendAllText(_path, $"{Convert.ToHexString(hash).ToLowerInvariant()}  {name}\n");
        _byName[name] = hash;
    }
}
