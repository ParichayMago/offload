using System.Text;

namespace Offload;

/// <summary>
/// One run's turn at an archive. Two runs copying into the same archive at once get in each other's
/// way: lines of a checksum list written over one another, two pictures after the same name. So a run
/// keeps offload.lock at the top of the archive open for itself alone, and a second run waits until it
/// is let go. The system lets go of it when a run ends, however it ends, so a run that crashed never
/// keeps the next one out. The file itself stays: removing it would let two waiting runs both get in.
/// </summary>
internal sealed class ArchiveTurn : IDisposable
{
    public const string FileName = "offload.lock";

    private const string Explanation =
        "offload holds this file open while it copies into this archive, so that a second run started at the\n" +
        "same time waits for the first to finish. It can be deleted whenever no run is going.\n";

    private static readonly TimeSpan TryAgainAfter = TimeSpan.FromMilliseconds(250);

    private readonly FileStream _held;

    private ArchiveTurn(FileStream held) => _held = held;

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

            Explain(held);
            return new ArchiveTurn(held);
        }
    }

    public void Dispose() => _held.Dispose();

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

    private static void Explain(FileStream file)
    {
        try
        {
            if (file.Length > 0)
                return;

            file.Write(Encoding.ASCII.GetBytes(Explanation));
            file.Flush();
        }
        catch (IOException)
        {
            // The file does its work empty too.
        }
    }
}
