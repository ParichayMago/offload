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

internal sealed record FileResult(CardFile File, DateOnly Day, Outcome Outcome, string? ArchivePath, string? Problem);

/// <summary>Copies shots into day folders and proves each copy against the card.</summary>
internal sealed class Archiver
{
    private const int BufferSize = 1 << 20;
    private const string PartialSuffix = ".partial";

    private readonly string _archiveRoot;
    private readonly Action<string, long>? _progress;
    private readonly byte[] _buffer = new byte[BufferSize];
    private readonly Dictionary<string, ChecksumList> _checksums = new();
    private long _bytesDone;

    /// <summary>Lets tests damage a copy between writing and reading back.</summary>
    internal Action<string>? BeforeReadBack { get; set; }

    /// <param name="progress">Called with the file being worked on and the bytes dealt with so far.</param>
    public Archiver(string archiveRoot, Action<string, long>? progress = null)
    {
        _archiveRoot = Path.GetFullPath(archiveRoot);
        _progress = progress;
    }

    public static string DayFolderName(DateOnly day) => day.ToString("yyyy-MM-dd");

    public IReadOnlyList<FileResult> Archive(Shot shot, CancellationToken cancel = default)
    {
        var dayFolder = Path.Combine(_archiveRoot, DayFolderName(shot.Day));
        var results = new List<FileResult>();
        var cardHashes = new Dictionary<ShotFile, byte[]>();
        var pending = shot.Files.ToList();

        void Fail(ShotFile file, string problem)
        {
            pending.Remove(file);
            results.Add(new FileResult(file.File, shot.Day, Outcome.Failed, null, problem));
            Finished(file);
        }

        ChecksumList checksums;
        try
        {
            if (!_checksums.TryGetValue(dayFolder, out checksums!))
                _checksums[dayFolder] = checksums = new ChecksumList(dayFolder);
        }
        catch (Exception e) when (IsFileTrouble(e))
        {
            foreach (var file in pending.ToList())
                Fail(file, e.Message);
            return results;
        }

        // Two cameras, or one camera whose counter has rolled over, can produce different pictures with the
        // same name on the same day. Nothing in the archive is ever overwritten: the whole shot moves on to
        // IMG_0001-2.*, IMG_0001-3.* and so on until every one of its files is either new or already there.
        var alreadyThere = new HashSet<ShotFile>();
        for (var attempt = 1; ; attempt++)
        {
            var counter = attempt == 1 ? "" : $"-{attempt}";
            var nameTaken = false;
            alreadyThere.Clear();

            foreach (var file in pending.ToList())
            {
                var target = Path.Combine(dayFolder, file.ArchiveName(counter));
                try
                {
                    if (Directory.Exists(target))
                        nameTaken = true;
                    else if (File.Exists(target))
                    {
                        if (SameContent(file, target, checksums, cardHashes, cancel))
                            alreadyThere.Add(file);
                        else
                            nameTaken = true;
                    }
                }
                catch (Exception e) when (IsFileTrouble(e))
                {
                    Fail(file, e.Message);
                }

                if (nameTaken)
                    break;
            }

            if (nameTaken)
                continue;

            foreach (var file in pending)
            {
                var target = Path.Combine(dayFolder, file.ArchiveName(counter));
                if (alreadyThere.Contains(file))
                {
                    results.Add(new FileResult(file.File, shot.Day, Outcome.AlreadyArchived, target, null));
                    Finished(file);
                    continue;
                }

                try
                {
                    cardHashes.TryGetValue(file, out var earlierHash);
                    var problem = CopyAndProve(file, target, checksums, earlierHash, cancel);
                    results.Add(problem is null
                        ? new FileResult(file.File, shot.Day, Outcome.Copied, target, null)
                        : new FileResult(file.File, shot.Day, Outcome.Failed, null, problem));
                }
                catch (Exception e) when (IsFileTrouble(e))
                {
                    results.Add(new FileResult(file.File, shot.Day, Outcome.Failed, null, e.Message));
                }

                Finished(file);
            }

            return results;
        }
    }

    private bool SameContent(
        ShotFile file, string archived, ChecksumList checksums, Dictionary<ShotFile, byte[]> cardHashes, CancellationToken cancel)
    {
        if (new FileInfo(archived).Length != file.File.Length)
            return false;

        _progress?.Invoke(file.File.RelativePath, _bytesDone);
        if (!cardHashes.TryGetValue(file, out var cardHash))
        {
            using var card = OpenForReading(file.File.FullPath);
            cardHashes[file] = cardHash = Hash(card, cancel);
        }

        if (!cardHash.AsSpan().SequenceEqual(HashArchived(archived, cancel)))
            return false;

        // Files archived before checksums were kept, or put there by hand, are taken on once proven.
        var name = Path.GetFileName(archived);
        if (checksums.Find(name) is not { } recorded || !recorded.AsSpan().SequenceEqual(cardHash))
            checksums.Record(name, cardHash);
        return true;
    }

    /// <returns>Null when the copy is proven good, otherwise what went wrong.</returns>
    private string? CopyAndProve(
        ShotFile file, string target, ChecksumList checksums, byte[]? earlierCardHash, CancellationToken cancel)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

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

            if (earlierCardHash is not null && !cardHash.AsSpan().SequenceEqual(earlierCardHash))
                return "the card gave different data when read a second time; the card or reader may be failing";

            File.SetLastWriteTimeUtc(partial, File.GetLastWriteTimeUtc(file.File.FullPath));
            BeforeReadBack?.Invoke(partial);

            if (!cardHash.AsSpan().SequenceEqual(HashArchived(partial, cancel)))
                return "the copy in the archive did not match the card when read back";

            File.Move(partial, target);
            checksums.Record(Path.GetFileName(target), cardHash);
            return null;
        }
        finally
        {
            File.Delete(partial);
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
