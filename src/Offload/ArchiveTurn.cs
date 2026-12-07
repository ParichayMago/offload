using System.Text;

namespace Offload;

/// <summary>
/// One run's turn at an archive. Two runs copying into the same archive at once get in each other's
/// way: lines of a checksum list written over one another, two pictures after the same name. So a run
/// keeps offload.lock at the top of the archive open for itself alone, and a second run waits until it
/// is let go. The system lets go of it when a run ends, however it ends, so a run that crashed never
/// keeps the next one out. The file itself stays: removing it would let two waiting runs both get in.
///
/// The file also says whether the run that last held it came to an end. One that was killed, or lost
/// power, may have left unfinished copies behind, and that is how the next run knows to look for them.
/// </summary>
internal sealed class ArchiveTurn : IDisposable
{
    public const string FileName = "offload.lock";

    private const string Explanation =
        "offload holds this file open while it copies into this archive, so that a second run started at the\n" +
        "same time waits for the first to finish. It can be deleted whenever no run is going.\n";

    private const string InProgress = "last run: in progress";
    private const string Finished = "last run: finished";

    private static readonly TimeSpan TryAgainAfter = TimeSpan.FromMilliseconds(250);

    private readonly FileStream _held;
    private bool _leaveUnfinished;

    private ArchiveTurn(FileStream held)
    {
        _held = held;
        LastRunWasCutShort = !Read().Contains(Finished);

        // On the drive before any copy is begun, so that even a power cut leaves it standing.
        Write(InProgress, ontoTheDrive: true);
    }

    /// <summary>
    /// True when the run that last had the archive did not come to an end, or when nothing is known
    /// about it. It may have left unfinished copies in the day folders.
    /// </summary>
    public bool LastRunWasCutShort { get; }

    /// <summary>
    /// For a run that ends in good order but knows it may leave an unfinished copy behind, or could not
    /// clear away those it found: the next run is to look again.
    /// </summary>
    public void LeaveUnfinished() => _leaveUnfinished = true;

    /// <summary>Takes the turn, waiting for as long as another run has it.</summary>
    /// <param name="onWait">Called once, when another run turns out to have the archive.</param>
    /// <returns>
    /// The turn, to be given up at the end of the run. Null when the archive cannot be written to at all:
    /// the run goes ahead without one, and the copy says what is wrong.
    /// </returns>
    public static ArchiveTurn? Take(string archive, Action onWait, CancellationToken cancel = default)
    {
        var path = Path.Combine(archive, FileName);
        var waiting = false;
        var seemedFree = false;

        while (true)
        {
            FileStream held;
            try
            {
                held = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (HeldByAnotherRun(path))
                {
                    seemedFree = false;
                    if (!waiting)
                        onWait();
                    waiting = true;

                    cancel.WaitHandle.WaitOne(TryAgainAfter);
                    cancel.ThrowIfCancellationRequested();
                    continue;
                }

                // Free, yet not to be had: the archive cannot be written to. One more try settles it, in
                // case the other run let go between the two looks.
                if (seemedFree)
                    return null;
                seemedFree = true;
                continue;
            }

            return new ArchiveTurn(held);
        }
    }

    public void Dispose()
    {
        if (!_leaveUnfinished)
            Write(Finished, ontoTheDrive: false);
        _held.Dispose();
    }

    private static bool HeldByAnotherRun(string path)
    {
        try
        {
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                return false;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    private string[] Read()
    {
        try
        {
            // More than this is not ours.
            var bytes = new byte[1024];
            _held.Position = 0;
            var read = _held.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            return Encoding.ASCII.GetString(bytes, 0, read).Split('\n');
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
    }

    private void Write(string state, bool ontoTheDrive)
    {
        try
        {
            _held.SetLength(0);
            _held.Position = 0;
            _held.Write(Encoding.ASCII.GetBytes(Explanation + state + "\n"));
            _held.Flush(ontoTheDrive);
        }
        catch (IOException)
        {
            // Without the note the file still keeps a second run waiting, and the next run looks for
            // unfinished copies whether or not it needs to.
        }
    }
}
