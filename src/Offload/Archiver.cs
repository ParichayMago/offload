using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Offload;

internal enum Outcome
{
    /// <summary>Copied in this run, then read back from the archive and matched against the card.</summary>
    Copied,

    /// <summary>An identical file was already in the archive; both were read in full and matched.</summary>
    AlreadyArchived,

    Failed,
}

/// <param name="Folder">The name of the day's folder in the archive.</param>
internal sealed record FileResult(ShotFile Source, DateOnly Day, string Folder, Outcome Outcome, string? ArchivePath, string? Problem)
{
    public CardFile File => Source.File;

    /// <summary>
    /// For a file that was already in the archive in a folder inside the day's folder: that folder,
    /// relative to the day's folder. Null for a file in the day's folder itself.
    /// </summary>
    public string? Inside { get; init; }

    /// <summary>
    /// For a file of a card whose clock is corrected: a copy of it that is still where an earlier run
    /// without the correction filed it, relative to the archive folder. Null when there is none.
    /// </summary>
    public string? SecondCopy { get; init; }
}

internal enum Suspicion
{
    /// <summary>The checksum on record says this was a copy of the card's file; it no longer is.</summary>
    ChangedCopyOfCardFile,

    /// <summary>The file no longer matches the checksum on record, and was never the card's file.</summary>
    ChangedAndNotOnThisCard,

    /// <summary>No checksum on record; it has the name and size of the card's file but other contents.</summary>
    SameSizeButNoRecord,

    /// <summary>The checksum on record says the card's file was archived under this name; it is gone.</summary>
    MissingCopyOfCardFile,

    /// <summary>A file on record under this name is gone, and it was never the card's file.</summary>
    MissingAndNotOnThisCard,

    CannotBeRead,
}

/// <summary>A file in the archive that is not, or may not be, what was once copied there, or is no longer there.</summary>
/// <param name="ArchivePath">Relative to the archive folder.</param>
/// <param name="CardCopyName">The name under which the card's own file is now safely in the same folder, if it is.</param>
/// <param name="Reason">For a file that cannot be read, what the system said.</param>
internal sealed record ArchiveWarning(string ArchivePath, Suspicion Suspicion, string? CardCopyName, string? Reason);

internal enum StopReason
{
    CardGone,
    ArchiveGone,

    /// <summary>Stopped from outside, as with Ctrl+C.</summary>
    Interrupted,
}

/// <summary>A run that ended before the last file.</summary>
/// <param name="Folder">The folder of the card or the archive that went.</param>
/// <param name="At">The file the copy had reached when the card or the archive went.</param>
internal sealed record EarlyStop(StopReason Reason, string? Folder = null, CardFile? At = null);

/// <summary>Copies shots into day folders and proves each copy against the card.</summary>
internal sealed class Archiver
{
    private const int BufferSize = 1 << 20;
    public const string PartialSuffix = ".partial";
    private const string ArchiveGone = "the archive folder is no longer there";

    private readonly string _archiveRoot;
    private readonly DayFolders _dayFolders;
    private readonly Action<string, long>? _progress;
    private readonly byte[] _buffer = new byte[BufferSize];
    private readonly Dictionary<string, ChecksumList> _checksums = new();
    private readonly Dictionary<string, ArchiveWarning> _warnings = new();
    private readonly List<string> _redated = new();
    private readonly HashSet<string> _atTopOfArchive = new();
    private readonly Dictionary<string, InnerFolders> _innerFolders = new();
    private readonly Dictionary<string, FrameNames> _frameNames = new();
    private long _bytesDone;

    /// <summary>Lets tests damage a copy between writing and reading back.</summary>
    internal Action<string>? BeforeReadBack { get; set; }

    /// <param name="dayFolders">The archive's day folders, if they have been read already.</param>
    /// <param name="progress">Called with the file being worked on and the bytes dealt with so far.</param>
    public Archiver(string archiveRoot, DayFolders? dayFolders = null, Action<string, long>? progress = null)
    {
        _archiveRoot = Path.GetFullPath(archiveRoot);
        _dayFolders = dayFolders ?? DayFolders.Read(_archiveRoot);
        _progress = progress;

        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(_archiveRoot))
                _atTopOfArchive.Add(Path.GetFileName(entry));
        }
        catch (Exception e) when (IsFileTrouble(e))
        {
            // An archive that cannot even be listed is found gone, or fails, at the first file.
        }
    }

    /// <summary>Files found in the archive during the run that are not what was once copied there.</summary>
    public IReadOnlyList<ArchiveWarning> Warnings =>
        _warnings.Values.OrderBy(w => w.ArchivePath, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Archive files, relative to the archive folder, whose impossible date was replaced by the card's.</summary>
    public IReadOnlyList<string> Redated => _redated;

    /// <summary>
    /// True when a copy may still be lying in the archive under its unfinished name, because it could
    /// not be removed or the archive went away with it.
    /// </summary>
    public bool MayHaveLeftUnfinishedCopy { get; private set; }

    /// <summary>Set when the run ended before the last file.</summary>
    public EarlyStop? Stopped { get; private set; }

    /// <summary>
    /// Archives every shot on the card, in order. When a file fails and the card or the archive turns out
    /// to be gone, the run stops there, because every file after it would fail the same way. A run that
    /// is cancelled stops too, and what it had finished is returned like any other result.
    /// </summary>
    public IReadOnlyList<FileResult> Archive(CardContents card, CancellationToken cancel = default)
    {
        var results = new List<FileResult>();
        foreach (var shot in card.Shots)
        {
            var ofShot = new List<FileResult>();
            try
            {
                Archive(shot, ofShot, cancel);
            }
            catch (OperationCanceledException)
            {
                Stopped = new EarlyStop(StopReason.Interrupted);
                results.AddRange(ofShot);
                break;
            }

            var failed = ofShot.FirstOrDefault(r => r.Outcome == Outcome.Failed);
            if (failed is not null && WhatIsGone(card) is { } gone)
            {
                // What failed in this shot failed for want of the card or the archive, so it counts as not reached.
                Stopped = new EarlyStop(gone, gone == StopReason.ArchiveGone ? _archiveRoot : card.Root, failed.File);
                MayHaveLeftUnfinishedCopy |= gone == StopReason.ArchiveGone;
                results.AddRange(ofShot.Where(r => r.Outcome != Outcome.Failed));
                break;
            }

            results.AddRange(ofShot);
        }

        return results;
    }

    /// <param name="results">Filled as each file is dealt with, so that it holds what was done if the run is cancelled.</param>
    private void Archive(Shot shot, List<FileResult> results, CancellationToken cancel)
    {
        var folderName = _dayFolders.NameFor(shot.Day);
        var dayFolder = Path.Combine(_archiveRoot, folderName);
        var cardHashes = new Dictionary<ShotFile, byte[]>();
        var pending = shot.Files.ToList();

        void Fail(ShotFile file, string problem)
        {
            pending.Remove(file);
            results.Add(new FileResult(file, shot.Day, folderName, Outcome.Failed, null, problem));
            Finished(file);
        }

        if (ArchiveIsGone())
        {
            foreach (var file in pending.ToList())
                Fail(file, ArchiveGone);
            return;
        }

        ChecksumList checksums;
        FrameNames frameNames;
        try
        {
            if (!_checksums.TryGetValue(dayFolder, out checksums!))
                _checksums[dayFolder] = checksums = new ChecksumList(dayFolder);
            if (!_frameNames.TryGetValue(dayFolder, out frameNames!))
                _frameNames[dayFolder] = frameNames = new FrameNames(dayFolder, checksums.Names);
        }
        catch (Exception e) when (IsFileTrouble(e))
        {
            foreach (var file in pending.ToList())
                Fail(file, e.Message);
            return;
        }

        // Two cameras, or one camera whose counter has rolled over, can produce different pictures with the
        // same name on the same day. Nothing in the archive is ever overwritten: the whole shot moves on to
        // IMG_0001-2.*, IMG_0001-3.* and so on until every one of its files is either new or already there,
        // and no other picture goes by that name: an IMG_0001.JPG beside another camera's IMG_0001.CR3
        // would pass for that raw file's JPEG.
        var alreadyThere = new Dictionary<ShotFile, string>();
        var suspects = new List<Suspect>();
        string counter;
        for (var attempt = 1; ; attempt++)
        {
            counter = attempt == 1 ? "" : $"-{attempt}";
            var nameTaken = false;
            var suspectsBefore = suspects.Count;
            alreadyThere.Clear();

            foreach (var file in pending.ToList())
            {
                try
                {
                    var (name, heldAt) = Examine(
                        file, Path.Combine(dayFolder, file.ArchiveName(counter)), checksums, cardHashes, suspects, cancel);
                    if (name == Name.HoldsThisFile)
                        alreadyThere[file] = heldAt;
                    nameTaken = name == Name.Taken;
                }
                catch (Exception e) when (IsFileTrouble(e))
                {
                    Fail(file, e.Message);
                }

                if (nameTaken)
                    break;
            }

            if (!nameTaken)
            {
                var raisedHere = suspects.GetRange(suspectsBefore, suspects.Count - suspectsBefore);
                var wasHere = raisedHere.Any(s => s.Suspicion == Suspicion.MissingCopyOfCardFile);
                nameTaken = IsAnotherPicturesName(shot, pending, counter, dayFolder, checksums, frameNames, alreadyThere, wasHere);

                // A shot that belongs under the next name is not missing from under this one.
                if (nameTaken)
                    suspects.RemoveAll(s => raisedHere.Contains(s) && s.Suspicion == Suspicion.MissingCopyOfCardFile);
            }

            if (!nameTaken)
                break;
        }

        foreach (var file in pending)
        {
            if (alreadyThere.TryGetValue(file, out var heldAt))
            {
                var inside = Path.GetRelativePath(dayFolder, Path.GetDirectoryName(heldAt)!);
                results.Add(new FileResult(file, shot.Day, folderName, Outcome.AlreadyArchived, heldAt, null)
                {
                    Inside = inside == "." ? null : inside,
                });
                Finished(file);
                continue;
            }

            var target = Path.Combine(dayFolder, file.ArchiveName(counter));
            try
            {
                cardHashes.TryGetValue(file, out var earlierHash);
                var problem = CopyAndProve(file, target, checksums, earlierHash, cancel);
                if (problem is null)
                    frameNames.Add(Path.GetFileName(target));
                results.Add(problem is null
                    ? new FileResult(file, shot.Day, folderName, Outcome.Copied, target, null)
                    : new FileResult(file, shot.Day, folderName, Outcome.Failed, null, problem));
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                results.Add(new FileResult(file, shot.Day, folderName, Outcome.Failed, null, e.Message));
            }

            Finished(file);
        }

        // With the archive gone, all that looked wrong with this shot's files in it is that they were not there.
        if (results.Any(r => r.Outcome == Outcome.Failed) && ArchiveIsGone())
            return;

        foreach (var suspect in suspects)
        {
            var cardCopy = suspect.Suspicion is Suspicion.ChangedAndNotOnThisCard or Suspicion.MissingAndNotOnThisCard
                ? null
                : results.FirstOrDefault(r => r.File == suspect.File.File)?.ArchivePath;
            Warn(new ArchiveWarning(
                Path.GetRelativePath(_archiveRoot, suspect.ArchivePath), suspect.Suspicion,
                cardCopy is null ? null : Path.GetRelativePath(dayFolder, cardCopy), suspect.Reason));
        }

        if (shot.DayOnCameraClock != shot.Day)
            FindCopiesUnderUncorrectedDay(shot, results, cardHashes, checksums, cancel);
    }

    /// <summary>
    /// A card whose clock is corrected may have been run before without the correction, which filed
    /// some of its pictures under another day. Nothing in the archive is ever deleted or moved, so those
    /// copies are still there. Each one found, by its name and proven by reading it, is noted with the
    /// file's result, so that the report can say which files are now in the archive twice.
    /// </summary>
    private void FindCopiesUnderUncorrectedDay(
        Shot shot, List<FileResult> results, Dictionary<ShotFile, byte[]> cardHashes, ChecksumList checksums,
        CancellationToken cancel)
    {
        foreach (var folderName in _dayFolders.Existing(shot.DayOnCameraClock))
        {
            var folder = Path.Combine(_archiveRoot, folderName);
            for (var i = 0; i < results.Count; i++)
            {
                var (result, file) = (results[i], results[i].Source);
                if (result.ArchivePath is null || result.SecondCopy is not null)
                    continue;

                var onCard = cardHashes.GetValueOrDefault(file) ?? checksums.Find(Path.GetFileName(result.ArchivePath));
                if (onCard is null)
                    continue;

                try
                {
                    // Under its own name, or under IMG_0001-2 if that name was taken there.
                    var copy = Directory
                        .EnumerateFiles(folder, file.Head + "*" + file.Tail + file.Extension)
                        .FirstOrDefault(path => new FileInfo(path).Length == file.File.Length && Same(HashArchived(path, cancel), onCard));
                    if (copy is not null)
                        results[i] = result with { SecondCopy = Path.GetRelativePath(_archiveRoot, copy) };
                }
                catch (Exception e) when (IsFileTrouble(e))
                {
                    // The card's file is safely in the archive either way; only the note about a second copy is lost.
                }
            }
        }
    }

    /// <summary>
    /// True when a shot must not be given a name because another picture in the day's folder goes by it,
    /// under whatever extension. A file there that is not the shot's own is another picture unless it says
    /// it was taken at the same moment by the same camera, as the JPEGs of a camera that writes its raw
    /// files to one card and its JPEGs to a second do.
    /// </summary>
    /// <param name="alreadyThere">The shot's files that the archive holds under this name.</param>
    /// <param name="wasHere">True when the checksum list says a file of the shot was archived under this name.</param>
    private static bool IsAnotherPicturesName(
        Shot shot, List<ShotFile> pending, string counter, string dayFolder, ChecksumList checksums, FrameNames frameNames,
        Dictionary<ShotFile, string> alreadyThere, bool wasHere)
    {
        // A shot that is already here stays, whatever is beside it: moving on would copy it a second time.
        if (pending.All(alreadyThere.ContainsKey) || alreadyThere.Values.Any(held => Path.GetDirectoryName(held) == dayFolder))
            return false;

        var own = shot.Files.Select(f => f.ArchiveName(counter)).ToHashSet(StringComparer.Ordinal);
        var others = frameNames.Of(shot.Frame + counter).Where(name => !own.Contains(name)).ToList();

        var present = others.Where(name => File.Exists(Path.Combine(dayFolder, name))).ToList();
        if (present.Count > 0)
            return !present.All(name =>
                shot.Capture is { } ofShot
                && Capture.Read(Path.Combine(dayFolder, name)) is { } ofOther
                && ofShot.IsSamePictureAs(ofOther));

        // With nothing else here now, a shot that the checksum list places here goes back here. Failing
        // that, the name stays kept for a picture on record that has gone missing, as it does for one
        // that had the very name of a file on the card.
        return !wasHere
            && others.Any(name => checksums.Find(name) is { } recorded && !IsUnderAnotherName(checksums, dayFolder, name, recorded));
    }

    /// <summary>
    /// True for a file on record that was renamed within its folder, as when tidying up after a bad copy:
    /// what was recorded under its name is in the folder under another.
    /// </summary>
    private static bool IsUnderAnotherName(ChecksumList checksums, string folder, string name, byte[] recorded) =>
        checksums.NamesOf(recorded).Any(other => other != name && File.Exists(Path.Combine(folder, other)));

    /// <summary>
    /// True when the archive has gone away: its folder is missing, or, where an unplugged drive leaves an
    /// empty folder behind, nothing that was at its top is there any more.
    /// </summary>
    private bool ArchiveIsGone() =>
        !Directory.Exists(_archiveRoot)
        || (_atTopOfArchive.Count > 0 && !_atTopOfArchive.Any(name => Path.Exists(Path.Combine(_archiveRoot, name))));

    private StopReason? WhatIsGone(CardContents card) =>
        ArchiveIsGone() ? StopReason.ArchiveGone : card.IsGone() ? StopReason.CardGone : null;

    private enum Name
    {
        Free,
        HoldsThisFile,
        Taken,
    }

    private sealed record Suspect(ShotFile File, string ArchivePath, Suspicion Suspicion, string? Reason = null);

    /// <summary>
    /// Looks at what the archive has under the name a card file would get: in the day folder itself and,
    /// when the card's file is not there, in the folders inside it. A file in the day folder that is
    /// neither the card's file nor a sound different picture is added to <paramref name="suspects"/>.
    /// </summary>
    /// <returns>What goes for the name and, when the archive already holds the card's file, where.</returns>
    private (Name Name, string HeldAt) Examine(
        ShotFile file, string target, ChecksumList checksums, Dictionary<ShotFile, byte[]> cardHashes,
        List<Suspect> suspects, CancellationToken cancel)
    {
        (Name, string) TakenUnlessInside() =>
            FindInside(file, target, checksums, cardHashes, cancel) is { } inside
                ? (Name.HoldsThisFile, inside)
                : (Name.Taken, target);

        if (Directory.Exists(target))
            return TakenUnlessInside();

        var name = Path.GetFileName(target);
        var recorded = checksums.Find(name);
        if (!File.Exists(target))
        {
            // A picture put into, or moved into, a folder inside its day folder is neither new nor missing.
            if (FindInside(file, target, checksums, cardHashes, cancel) is { } inside)
                return (Name.HoldsThisFile, inside);

            if (recorded is null)
                return (Name.Free, target);

            // The checksum list says a file was archived under this name, and it is gone. If it was the
            // card's file it goes back here. If not, the name stays kept for the missing picture, so that
            // the card it came from can put it back where it was.
            if (Same(recorded, CardHash(file, cardHashes, cancel)))
            {
                suspects.Add(new Suspect(file, target, Suspicion.MissingCopyOfCardFile));
                return (Name.Free, target);
            }

            if (IsUnderAnotherName(checksums, Path.GetDirectoryName(target)!, name, recorded))
                return (Name.Free, target);

            suspects.Add(new Suspect(file, target, Suspicion.MissingAndNotOnThisCard));
            return (Name.Taken, target);
        }

        // With no checksum on record, a different size is all there is to go on: a different picture.
        if (recorded is null && new FileInfo(target).Length != file.File.Length)
            return TakenUnlessInside();

        var onCard = CardHash(file, cardHashes, cancel);
        byte[] inArchive;
        try
        {
            inArchive = HashArchived(target, cancel);
        }
        catch (Exception e) when (IsFileTrouble(e))
        {
            suspects.Add(new Suspect(file, target, Suspicion.CannotBeRead, e.Message));
            return TakenUnlessInside();
        }

        if (Same(inArchive, onCard))
        {
            // Files archived before checksums were kept, or put there by hand, are taken on once proven.
            checksums.Record(name, onCard);
            ReplaceImpossibleDate(file, target);
            return (Name.HoldsThisFile, target);
        }

        if (recorded is null)
            suspects.Add(new Suspect(file, target, Suspicion.SameSizeButNoRecord));
        else if (!Same(recorded, inArchive))
            suspects.Add(new Suspect(
                file, target, Same(recorded, onCard) ? Suspicion.ChangedCopyOfCardFile : Suspicion.ChangedAndNotOnThisCard));

        return TakenUnlessInside();
    }

    /// <summary>
    /// Looks for the card's file in the folders inside the day folder: a file there with the name it
    /// would get, proven like any other by reading both in full.
    /// </summary>
    /// <returns>Where the card's file is, or null when it is not in any of those folders.</returns>
    private string? FindInside(
        ShotFile file, string target, ChecksumList checksums, Dictionary<ShotFile, byte[]> cardHashes, CancellationToken cancel)
    {
        var dayFolder = Path.GetDirectoryName(target)!;
        if (!_innerFolders.TryGetValue(dayFolder, out var innerFolders))
            _innerFolders[dayFolder] = innerFolders = new InnerFolders(dayFolder);

        foreach (var path in innerFolders.Find(Path.GetFileName(target), file.File.Length))
        {
            var onCard = CardHash(file, cardHashes, cancel);
            try
            {
                if (!Same(HashArchived(path, cancel), onCard))
                    continue;
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                continue;
            }

            // The checksum list keeps these with their folder, as sha256sum does.
            checksums.Record(Path.GetRelativePath(dayFolder, path).Replace(Path.DirectorySeparatorChar, '/'), onCard);
            return path;
        }

        return null;
    }

    /// <summary>
    /// An archive can hold pictures dated 1901, left by a copy that ended just as the card was pulled out.
    /// Cards cannot hold a date before 1980, so one that early is never the picture's own and gives way
    /// to the card's. Any later date is left alone: it may have been set on purpose.
    /// </summary>
    private void ReplaceImpossibleDate(ShotFile file, string target)
    {
        const int FirstYearOnCards = 1980;

        try
        {
            if (File.GetLastWriteTime(target).Year >= FirstYearOnCards || file.File.Modified.Year < FirstYearOnCards)
                return;

            File.SetLastWriteTime(target, file.File.Modified);
            _redated.Add(Path.GetRelativePath(_archiveRoot, target));
        }
        catch (Exception e) when (IsFileTrouble(e))
        {
            // The picture itself is proven; only its date stays wrong.
        }
    }

    private byte[] CardHash(ShotFile file, Dictionary<ShotFile, byte[]> cardHashes, CancellationToken cancel)
    {
        if (!cardHashes.TryGetValue(file, out var hash))
        {
            _progress?.Invoke(file.File.RelativePath, _bytesDone);
            using var card = OpenForReading(file.File.FullPath);
            cardHashes[file] = hash = Hash(card, cancel);
        }

        return hash;
    }

    private void Warn(ArchiveWarning warning)
    {
        // Two files on a card can meet the same archive file; the warning that can point to a good copy wins.
        if (!_warnings.TryGetValue(warning.ArchivePath, out var earlier) || (earlier.CardCopyName is null && warning.CardCopyName is not null))
            _warnings[warning.ArchivePath] = warning;
    }

    private static bool Same(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

    /// <returns>Null when the copy is proven good, otherwise what went wrong.</returns>
    private string? CopyAndProve(
        ShotFile file, string target, ChecksumList checksums, byte[]? earlierCardHash, CancellationToken cancel)
    {
        // Creating the day folder would also create a missing archive folder, and the pictures would
        // quietly go onto whatever disk is left where the archive drive was.
        if (ArchiveIsGone())
            return ArchiveGone;

        var dayFolder = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(dayFolder);
        _atTopOfArchive.Add(Path.GetFileName(dayFolder));

        // The file only gets its real name once it is proven, so a file with a real name in the archive is
        // always a complete one, even after a power cut or a pulled cable.
        var partial = target + PartialSuffix;
        try
        {
            byte[] cardHash;
            using (var card = OpenForReading(file.File.FullPath))
            using (var copy = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 0))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                long copied = 0;
                int read;
                while ((read = card.Read(_buffer, 0, _buffer.Length)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    hash.AppendData(_buffer, 0, read);
                    copy.Write(_buffer, 0, read);
                    copied += read;
                    _progress?.Invoke(file.File.RelativePath, _bytesDone + copied);
                }

                copy.Flush(flushToDisk: true);
                cardHash = hash.GetHashAndReset();
            }

            if (earlierCardHash is not null && !Same(cardHash, earlierCardHash))
                return "the card gave different data when read a second time; the card or reader may be failing";

            // The date as found when the card was looked through: the card may be gone by now.
            File.SetLastWriteTime(partial, file.File.Modified);
            BeforeReadBack?.Invoke(partial);

            if (!Same(cardHash, HashArchived(partial, cancel)))
                return "the copy in the archive did not match the card when read back";

            File.Move(partial, target);
            checksums.Record(Path.GetFileName(target), cardHash);
            return null;
        }
        finally
        {
            try
            {
                File.Delete(partial);
            }
            catch (Exception e) when (IsFileTrouble(e))
            {
                MayHaveLeftUnfinishedCopy = true;
                throw;
            }
        }
    }

    private void Finished(ShotFile file)
    {
        _bytesDone += file.File.Length;
        _progress?.Invoke(file.File.RelativePath, _bytesDone);
    }

    private static FileStream OpenForReading(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0, FileOptions.SequentialScan);

    private byte[] HashArchived(string path, CancellationToken cancel)
    {
        using var stream = OpenForReading(path);
        ForgetCachedCopy(stream.SafeFileHandle);
        return Hash(stream, cancel);
    }

    private byte[] Hash(Stream stream, CancellationToken cancel)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int read;
        while ((read = stream.Read(_buffer, 0, _buffer.Length)) > 0)
        {
            cancel.ThrowIfCancellationRequested();
            hash.AppendData(_buffer, 0, read);
        }

        return hash.GetHashAndReset();
    }

    private static bool IsFileTrouble(Exception e) => e is IOException or UnauthorizedAccessException;

    /// <summary>
    /// A file that was just written is still held in memory, and reading it back would be answered from
    /// there without touching the disk. On Linux we ask the system to let go of its copy first, so the
    /// read-back checks what the archive drive actually stored. Elsewhere this does nothing.
    /// </summary>
    private static void ForgetCachedCopy(SafeFileHandle file)
    {
        if (!OperatingSystem.IsLinux())
            return;

        try
        {
            const int DontNeed = 4; // POSIX_FADV_DONTNEED
            _ = posix_fadvise(file, 0, 0, DontNeed);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Only a stronger check is lost, not the check itself.
        }
    }

    [DllImport("libc")]
    private static extern int posix_fadvise(SafeFileHandle file, long offset, long length, int advice);
}
