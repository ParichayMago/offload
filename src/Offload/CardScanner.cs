namespace Offload;

/// <summary>One file found on the card.</summary>
internal sealed record CardFile(string FullPath, string RelativePath, long Length, DateTime Modified);

/// <summary>
/// A file that belongs to a shot. Its archive name is Head + Tail + Extension, with any counter the
/// archive needs inserted after Head, so that IMG_0001.CR3 and IMG_0001.JPG are always renamed together.
/// </summary>
internal sealed record ShotFile(CardFile File, string Head, string Tail, string Extension, bool IsMedia)
{
    public string ArchiveName(string counter) => Head + counter + Tail + Extension;
}

/// <summary>Everything the camera wrote for one press of the shutter: raw, JPEG, and any sidecar files.</summary>
/// <param name="Day">The shooting day it is filed under.</param>
/// <param name="Capture">What the picture itself says about its taking; null for video, sound and pictures that do not say.</param>
/// <param name="DayOnCameraClock">The shooting day going by the camera's clock as it was; differs from Day only when that clock was corrected.</param>
/// <param name="Camera">The camera model the shot names: inside the picture or, for a clip, in the XML file beside it. Null when it names none.</param>
internal sealed record Shot(IReadOnlyList<ShotFile> Files, DateOnly Day, Capture? Capture, DateOnly DayOnCameraClock, string? Camera)
{
    /// <summary>The name its files share, such as IMG_0001: what they are called before any extension or sidecar ending.</summary>
    public string Frame => Files[0].Head;
}

internal sealed record UnreadableFolder(string RelativePath, string Reason);

/// <param name="CameraIndexFiles">Not copied and never wanted; see <see cref="FileKinds.IsCameraIndex"/>.</param>
/// <param name="LeftBehind">Not copied, but nothing we recognise: the owner should be told about each one.</param>
/// <param name="ClockCorrected">True when the shots' days were worked out with a correction to the camera's clock.</param>
/// <param name="Empty">
/// Photos, clips and sound files of 0 bytes. There is nothing in them to copy, and what the camera meant
/// to write may still be recoverable from the card, so they are not shots and the card is not safe to format.
/// </param>
internal sealed record CardContents(
    string Root,
    IReadOnlyList<Shot> Shots,
    IReadOnlyList<CardFile> CameraIndexFiles,
    IReadOnlyList<CardFile> LeftBehind,
    IReadOnlyList<UnreadableFolder> UnreadableFolders,
    bool ClockCorrected,
    IReadOnlyList<CardFile> Empty)
{
    public int FileCount => Shots.Sum(s => s.Files.Count);
    public long ByteCount => Shots.Sum(s => s.Files.Sum(f => f.File.Length));

    /// <summary>The camera models that the card's pictures and clips name, the one with the most shots first.</summary>
    public IReadOnlyList<string> Cameras => Shots
        .Select(s => s.Camera)
        .OfType<string>()
        .GroupBy(camera => camera)
        .OrderByDescending(shots => shots.Count())
        .Select(shots => shots.Key)
        .ToList();

    /// <summary>
    /// True when the card has been pulled out: nothing at its top that pictures were found in is there
    /// any more, whether the card's folder went with it or was left behind empty.
    /// </summary>
    public bool IsGone() => !Shots
        .SelectMany(s => s.Files)
        .Select(f => f.File.RelativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0])
        .Distinct()
        .Any(name => Path.Exists(Path.Combine(Root, name)));
}

internal sealed class CardScanner
{
    private readonly string _root;
    private readonly TimeSpan _dayStarts;
    private readonly TimeSpan _clockCorrection;
    private readonly Action<int>? _progress;
    private readonly CancellationToken _cancel;

    private readonly List<Shot> _shots = new();
    private readonly List<CardFile> _cameraIndexFiles = new();
    private readonly List<CardFile> _leftBehind = new();
    private readonly List<UnreadableFolder> _unreadable = new();
    private readonly List<CardFile> _empty = new();
    private int _filesSeen;

    private CardScanner(string root, TimeSpan dayStarts, TimeSpan clockCorrection, Action<int>? progress, CancellationToken cancel)
    {
        _root = root;
        _dayStarts = dayStarts;
        _clockCorrection = clockCorrection;
        _progress = progress;
        _cancel = cancel;
    }

    /// <param name="dayStarts">Time of day at which a new shooting day begins; shots before it count towards the previous day.</param>
    /// <param name="progress">Called with the number of files looked at so far.</param>
    /// <param name="clockCorrection">What to add to the camera's times to get the real time, when its clock was off.</param>
    public static CardContents Scan(
        string root, TimeSpan dayStarts, Action<int>? progress = null, CancellationToken cancel = default,
        TimeSpan clockCorrection = default)
    {
        var scanner = new CardScanner(Path.GetFullPath(root), dayStarts, clockCorrection, progress, cancel);
        scanner.Visit(new DirectoryInfo(scanner._root));
        return new CardContents(
            scanner._root, scanner._shots, scanner._cameraIndexFiles, scanner._leftBehind, scanner._unreadable,
            clockCorrection != TimeSpan.Zero, scanner._empty);
    }

    private void Visit(DirectoryInfo folder)
    {
        _cancel.ThrowIfCancellationRequested();

        List<FileSystemInfo> entries;
        try
        {
            entries = folder.EnumerateFileSystemInfos()
                .Where(e => !FileKinds.IsComputerClutter(e.Name))
                .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _unreadable.Add(new UnreadableFolder(Relative(folder.FullName), e.Message));
            return;
        }

        GroupIntoShots(entries.OfType<FileInfo>().Select(ToCardFile).ToList());

        // A linked folder could lead back into itself; cards do not have them, so they are not followed.
        foreach (var sub in entries.OfType<DirectoryInfo>().Where(d => d.LinkTarget is null))
            Visit(sub);
    }

    private void GroupIntoShots(List<CardFile> files)
    {
        var cameraIndex = files.Where(f => FileKinds.IsCameraIndex(f.RelativePath)).ToList();
        _cameraIndexFiles.AddRange(cameraIndex);

        var allMedia = files.Except(cameraIndex).Where(f => FileKinds.IsMedia(Path.GetExtension(f.FullPath))).ToList();
        var empty = allMedia.Where(f => f.Length == 0).ToList();
        _empty.AddRange(empty);

        var media = allMedia.Except(empty).ToList();
        var others = files.Except(cameraIndex).Except(allMedia).ToList();

        var byStem = media
            .GroupBy(f => Stem(f), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.Select(f => new ShotFile(f, Stem(f), "", Path.GetExtension(f.FullPath), IsMedia: true)).ToList(),
                StringComparer.OrdinalIgnoreCase);

        // Sidecars travel with their picture or clip: IMG_0001.XMP with IMG_0001.CR3, MVI_0002.THM with
        // MVI_0002.MP4, and Sony's C0003M01.XML with C0003.MP4. The longest matching name wins.
        foreach (var other in others)
        {
            var stem = Stem(other);
            var owner = byStem.ContainsKey(stem)
                ? stem
                : byStem.Keys.Where(k => stem.StartsWith(k, StringComparison.OrdinalIgnoreCase)).MaxBy(k => k.Length);
            if (owner is null)
                _leftBehind.Add(other);
            else
                byStem[owner].Add(new ShotFile(
                    other, stem[..owner.Length], stem[owner.Length..], Path.GetExtension(other.FullPath), IsMedia: false));
        }

        foreach (var shotFiles in byStem.Values.OrderBy(v => v[0].File.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            _cancel.ThrowIfCancellationRequested();
            _shots.Add(ToShot(shotFiles));
            _filesSeen += shotFiles.Count;
            _progress?.Invoke(_filesSeen);
        }
    }

    private Shot ToShot(List<ShotFile> files)
    {
        var media = files.Where(f => f.IsMedia).ToList();
        var capture = media
            .Where(f => FileKinds.MayHoldCaptureTime(f.Extension))
            .Select(f => Capture.Read(f.File.FullPath))
            .FirstOrDefault(c => c is not null);

        // The camera's clock dates the files it writes as well, so a correction goes for either time.
        var taken = capture?.Taken ?? media.Min(f => f.File.Modified);
        var camera = capture?.Camera ?? files
            .Where(f => !f.IsMedia && f.Extension.Equals(".xml", StringComparison.OrdinalIgnoreCase))
            .Select(f => ClipSidecar.ReadCamera(f.File.FullPath))
            .FirstOrDefault(named => named is not null);
        return new Shot(
            files, DateOnly.FromDateTime(taken + _clockCorrection - _dayStarts), capture, DateOnly.FromDateTime(taken - _dayStarts),
            camera);
    }

    private CardFile ToCardFile(FileInfo file) =>
        new(file.FullName, Relative(file.FullName), file.Length, file.LastWriteTime);

    private static string Stem(CardFile file) => Path.GetFileNameWithoutExtension(file.FullPath);

    private string Relative(string fullPath) => Path.GetRelativePath(_root, fullPath);
}
