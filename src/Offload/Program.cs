namespace Offload;

internal static class Program
{
    private const int Safe = 0;
    private const int NotSafe = 1;
    private const int CouldNotStart = 2;
    private const int Interrupted = 130;

    public static int Main(string[] args)
    {
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };

        return Run(args, Console.Out, Console.IsOutputRedirected ? null : Console.Out, stop.Token);
    }

    /// <param name="statusOutput">Where to draw the live progress line, or null for none.</param>
    public static int Run(string[] args, TextWriter output, TextWriter? statusOutput = null, CancellationToken cancel = default)
    {
        var options = Options.Parse(args, out var error);
        if (options is null)
        {
            if (error is null)
            {
                output.WriteLine(Options.Usage);
                return Safe;
            }

            output.WriteLine(error);
            output.WriteLine("Run offload --help for instructions.");
            return CouldNotStart;
        }

        if (CheckFolders(options) is { } folderProblem)
        {
            output.WriteLine(folderProblem);
            return CouldNotStart;
        }

        output.WriteLine($"Card     {options.Card}");
        output.WriteLine($"Archive  {options.Archive}");
        output.WriteLine();

        var status = new StatusLine(statusOutput);
        try
        {
            var card = CardScanner.Scan(
                options.Card, options.DayStarts,
                seen => status.Show(() => $"Reading the card: {Report.Files(seen)}"), cancel);
            status.Clear();

            if (card.FileCount == 0 && card.UnreadableFolders.Count == 0)
            {
                output.WriteLine("No photos or videos were found on the card, so nothing was copied.");
                return CouldNotStart;
            }

            var days = card.Shots.Select(s => s.Day).Distinct().Count();
            output.WriteLine(
                $"Found {Report.Files(card.FileCount)} to archive ({Report.Size(card.ByteCount)}) " +
                $"from {(days == 1 ? "1 shooting day" : $"{days} shooting days")}.");
            if (card.CameraIndexFiles.Count > 0)
                output.WriteLine(
                    $"Not copying {(card.CameraIndexFiles.Count == 1 ? "1 index file" : $"{Report.Count(card.CameraIndexFiles.Count)} index files")} " +
                    "that the camera keeps for itself.");
            output.WriteLine();

            if (CheckSpace(options.Archive, card) is { } spaceProblem)
            {
                output.WriteLine(spaceProblem);
                return CouldNotStart;
            }

            var total = card.ByteCount;
            var archiver = new Archiver(options.Archive, (name, done) => status.Show(() =>
                $"{(total == 0 ? 100 : done * 100 / total),3}%  {Report.Size(done)} of {Report.Size(total)}  {name}"));

            var results = new List<FileResult>();
            foreach (var shot in card.Shots)
                results.AddRange(archiver.Archive(shot, cancel));
            status.Clear();

            return Report.Write(output, card, results, archiver.Warnings) ? Safe : NotSafe;
        }
        catch (OperationCanceledException)
        {
            status.Clear();
            output.WriteLine("Stopped before finishing. DO NOT FORMAT THIS CARD.");
            output.WriteLine("Run the same command again to carry on; files already in the archive are not copied twice.");
            return Interrupted;
        }
    }

    private static string? CheckFolders(Options options)
    {
        if (!Directory.Exists(options.Card))
            return $"The card folder does not exist: {options.Card}";

        // Creating a missing archive would quietly fill the wrong disk when the archive drive is not plugged in.
        if (!Directory.Exists(options.Archive))
            return $"The archive folder does not exist: {options.Archive}\n" +
                   "Check that the drive is connected, or create the folder first.";

        if (IsInside(options.Card, options.Archive) || IsInside(options.Archive, options.Card))
            return "The card and the archive must be separate folders; one of these is inside the other.";

        string? cardSign;
        try
        {
            cardSign = SignOfCameraCard(options.Archive);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"The archive folder cannot be opened: {e.Message}";
        }

        if (cardSign is not null)
        {
            var problem =
                $"Stopped before copying anything. The folder to copy into is a camera card ({cardSign}):\n" +
                $"  {options.Archive}\n" +
                "offload only reads from cards and never writes onto one.";

            // The usual cause is the two folders given the wrong way round.
            if (SignOfCameraCard(options.Card) is null)
                problem +=
                    " The card goes first and the archive second:\n" +
                    $"  offload {Quoted(options.Archive)} {Quoted(options.Card)}" +
                    (options.DayStarts == TimeSpan.Zero ? "" : $" --day-starts {options.DayStarts:hh\\:mm}");
            return problem;
        }

        return null;
    }

    /// <summary>
    /// Every camera keeps its pictures in a DCIM folder at the top of the card, so a folder that holds
    /// one, or lies inside one, is on a card. Returns how that shows, or null for an ordinary folder.
    /// </summary>
    private static string? SignOfCameraCard(string folder)
    {
        const string Dcim = "DCIM";

        if (Directory.EnumerateDirectories(folder).Any(d => Path.GetFileName(d).Equals(Dcim, StringComparison.OrdinalIgnoreCase)))
            return "it has a DCIM folder";

        return folder.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Contains(Dcim, StringComparer.OrdinalIgnoreCase)
            ? "it is inside a DCIM folder"
            : null;
    }

    private static string Quoted(string path) => path.Any(char.IsWhiteSpace) ? $"\"{path}\"" : path;

    private static bool IsInside(string folder, string outer)
    {
        var relative = Path.GetRelativePath(outer, folder);
        return relative == "."
            || (!Path.IsPathRooted(relative)
                && relative != ".."
                && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    private static string? CheckSpace(string archive, CardContents card)
    {
        long free;
        try
        {
            free = new DriveInfo(archive).AvailableFreeSpace;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null; // Some network locations cannot say; the copy itself reports a full disk.
        }

        long needed = 0;
        foreach (var shot in card.Shots)
        {
            var dayFolder = Path.Combine(archive, Archiver.DayFolderName(shot.Day));
            foreach (var file in shot.Files)
            {
                var existing = new FileInfo(Path.Combine(dayFolder, file.ArchiveName("")));
                if (!existing.Exists || existing.Length != file.File.Length)
                    needed += file.File.Length;
            }
        }

        return needed <= free
            ? null
            : $"The archive drive is too full: {Report.Size(needed)} still has to be copied and only " +
              $"{Report.Size(free)} is free. Nothing was copied.";
    }
}
