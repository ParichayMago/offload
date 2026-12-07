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

        ArchiveTurn? turn;
        try
        {
            turn = ArchiveTurn.Take(
                options.Archive,
                () =>
                {
                    output.WriteLine("Another offload run is copying into this archive. This one starts as soon as that one has finished.");
                    output.WriteLine();
                    output.Flush();
                },
                cancel);
        }
        catch (OperationCanceledException)
        {
            output.WriteLine("Stopped while waiting for the other run, before copying anything. DO NOT FORMAT THIS CARD.");
            return Interrupted;
        }

        using var turnAtArchive = turn;

        IReadOnlyList<UnfinishedCopy> unfinished = Array.Empty<UnfinishedCopy>();
        if (turn is { LastRunWasCutShort: true })
        {
            unfinished = UnfinishedCopies.Clear(options.Archive, out var allClear);
            Report.WriteUnfinishedCopies(output, unfinished);
            if (!allClear)
                turn.LeaveUnfinished();
        }

        // Whether the pictures those copies were of are still missing is only said at the end of the
        // run, because this run may be the one that brings them in.
        IReadOnlyList<string> StillMissing() => UnfinishedCopies.StillMissing(options.Archive, unfinished);

        var exitCode = Copy(options, output, statusOutput, cancel, turn, StillMissing, out var reported);
        if (!reported)
            Report.WriteStillMissing(output, StillMissing());
        return exitCode;
    }

    /// <param name="stillMissing">Asked for when the report is written.</param>
    /// <param name="reported">True when the run got as far as its report, which says what is still missing.</param>
    private static int Copy(
        Options options, TextWriter output, TextWriter? statusOutput, CancellationToken cancel, ArchiveTurn? turn,
        Func<IReadOnlyList<string>> stillMissing, out bool reported)
    {
        reported = false;

        if (SettleDayStart(options, out var dayStarts, out var rememberDayStart) is { } dayStartProblem)
        {
            output.WriteLine(dayStartProblem);
            return CouldNotStart;
        }

        output.WriteLine(
            $"Card     {options.Card}" +
            (options.ClockCorrection == TimeSpan.Zero
                ? ""
                : $" (camera clock corrected by {Options.ClockCorrectionText(options.ClockCorrection)})"));
        output.WriteLine(
            $"Archive  {options.Archive}" +
            (dayStarts == TimeSpan.Zero ? "" : $" (shooting days start at {ArchiveSettings.TimeOfDay(dayStarts)})"));
        output.WriteLine();

        var status = new StatusLine(statusOutput);
        try
        {
            var card = CardScanner.Scan(
                options.Card, dayStarts,
                seen => status.Show(() => $"Reading the card: {Report.Files(seen)}"), cancel, options.ClockCorrection);
            status.Clear();

            if (card.FileCount == 0 && card.UnreadableFolders.Count == 0 && card.Empty.Count == 0)
            {
                output.WriteLine("No photos or videos were found on the card, so nothing was copied.");
                return CouldNotStart;
            }

            var days = card.Shots.Select(s => s.Day).Distinct().Count();
            output.WriteLine(card.FileCount == 0
                ? "Found nothing that can be archived."
                : $"Found {Report.Files(card.FileCount)} to archive ({Report.Size(card.ByteCount)}) " +
                  $"from {(days == 1 ? "1 shooting day" : $"{days} shooting days")}{TakenWith(card.Cameras)}.");
            if (card.CameraIndexFiles.Count > 0)
                output.WriteLine(
                    $"Not copying {(card.CameraIndexFiles.Count == 1 ? "1 index file" : $"{Report.Count(card.CameraIndexFiles.Count)} index files")} " +
                    "that the camera keeps for itself.");

            DayFolders dayFolders;
            try
            {
                dayFolders = DayFolders.Read(options.Archive);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                output.WriteLine();
                output.WriteLine($"The archive folder cannot be opened: {e.Message}");
                return CouldNotStart;
            }

            if (CheckOneFolderPerDay(dayFolders, card) is { } dayFolderProblem)
            {
                output.WriteLine();
                output.WriteLine(dayFolderProblem);
                return CouldNotStart;
            }

            if (CheckSpace(options.Archive, dayFolders, card) is { } spaceProblem)
            {
                output.WriteLine();
                output.WriteLine(spaceProblem);
                return CouldNotStart;
            }

            // Only now, with pictures about to go in, is the start of day settled for good: a run that
            // never got this far must not decide it.
            if (rememberDayStart && card.FileCount > 0)
            {
                try
                {
                    ArchiveSettings.SaveDayStarts(options.Archive, dayStarts);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    output.WriteLine();
                    output.WriteLine($"The archive's settings could not be saved, so nothing was copied: {e.Message}");
                    return CouldNotStart;
                }

                if (options.DayStarts is not null)
                    output.WriteLine(
                        $"Shooting days in this archive start at {ArchiveSettings.TimeOfDay(dayStarts)} from now on; " +
                        "there is no need to give --day-starts again.");
            }

            output.WriteLine();

            var total = card.ByteCount;
            var archiver = new Archiver(options.Archive, dayFolders, (name, done) => status.Show(() =>
                $"{(total == 0 ? 100 : done * 100 / total),3}%  {Report.Size(done)} of {Report.Size(total)}  {name}"));

            var results = archiver.Archive(card, cancel);
            status.Clear();
            if (archiver.MayHaveLeftUnfinishedCopy)
                turn?.LeaveUnfinished();

            reported = true;
            var safe = Report.Write(output, card, results, archiver.Warnings, archiver.Redated, archiver.Stopped, stillMissing());
            return archiver.Stopped?.Reason == StopReason.Interrupted ? Interrupted : safe ? Safe : NotSafe;
        }
        catch (OperationCanceledException)
        {
            // Once the copy has begun, the archiver keeps what it had finished and the report says how far it got.
            status.Clear();
            output.WriteLine("Stopped before finishing. DO NOT FORMAT THIS CARD.");
            output.WriteLine("The card was still being looked through, so nothing had been copied yet.");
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
                    (options.DayStarts is { } asked ? $" --day-starts {ArchiveSettings.TimeOfDay(asked)}" : "") +
                    ClockOption(options);
            return problem;
        }

        return null;
    }

    /// <summary>
    /// Decides the start of the shooting day for this run: the archive's own, once it has one.
    /// </summary>
    /// <param name="toRemember">True when the archive has none yet and this run's is to become it.</param>
    /// <returns>Null, or why the run cannot go ahead.</returns>
    private static string? SettleDayStart(Options options, out TimeSpan dayStarts, out bool toRemember)
    {
        dayStarts = TimeSpan.Zero;
        toRemember = false;

        TimeSpan? onRecord;
        bool usedBefore;
        try
        {
            onRecord = ArchiveSettings.ReadDayStarts(options.Archive);
            usedBefore = ArchiveSettings.HasDayFolders(options.Archive);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return e.Message;
        }

        if (onRecord is { } recorded)
        {
            dayStarts = recorded;
            if (options.DayStarts is not { } asked || asked == recorded)
                return null;

            return
                $"Stopped before copying anything. Shooting days in this archive start at {ArchiveSettings.TimeOfDay(recorded)}, " +
                $"not {ArchiveSettings.TimeOfDay(asked)}.\n" +
                "Leave out --day-starts and offload uses the archive's own time. A card copied with two different " +
                "times ends up in the archive twice.\n" +
                $"To change the archive's time for good, edit {ArchiveSettings.PathIn(options.Archive)}. " +
                "Pictures already archived stay in the folders they are in.";
        }

        // An archive filled by an earlier version has day folders but no setting, and nothing says which
        // time they were made with. Guessing midnight would copy its after-midnight pictures a second time.
        if (options.DayStarts is null && usedBefore)
        {
            var command = $"offload {Quoted(options.Card)} {Quoted(options.Archive)}{ClockOption(options)} --day-starts";
            return
                "Stopped before copying anything. This archive already has day folders, but the time its shooting " +
                "days start at is not on record yet.\n" +
                "Give the time this archive has been filled with so far, once, and the archive remembers it:\n" +
                $"  {command} 00:00   if days change at midnight\n" +
                $"  {command} 04:00   if pictures taken after midnight go with the evening before";
        }

        dayStarts = options.DayStarts ?? TimeSpan.Zero;
        toRemember = true;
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

    /// <summary>
    /// Names the cameras the card's pictures say they were taken with, so that cards with the same
    /// name, as every Canon's EOS_DIGITAL, can be told apart. Empty when no picture names its camera.
    /// </summary>
    private static string TakenWith(IReadOnlyList<string> cameras) => cameras.Count switch
    {
        0 => "",
        1 => $", taken with {cameras[0]}",
        _ => $", taken with {string.Join(", ", cameras.Take(cameras.Count - 1))} and {cameras[^1]}",
    };

    /// <summary>The clock correction of this run, as it goes into a command suggested to the user.</summary>
    private static string ClockOption(Options options) =>
        options.ClockCorrection == TimeSpan.Zero ? "" : $" --clock {Options.ClockCorrectionText(options.ClockCorrection)}";

    private static string Quoted(string path) => path.Any(char.IsWhiteSpace) ? $"\"{path}\"" : path;

    private static bool IsInside(string folder, string outer)
    {
        var relative = Path.GetRelativePath(outer, folder);
        return relative == "."
            || (!Path.IsPathRooted(relative)
                && relative != ".."
                && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    /// <summary>
    /// With two folders starting with the same date there is no telling which one a day's pictures
    /// belong in, and picking the wrong one copies everything that is already in the other.
    /// </summary>
    private static string? CheckOneFolderPerDay(DayFolders dayFolders, CardContents card)
    {
        var crowded = card.Shots
            .Select(s => s.Day)
            .Distinct()
            .Order()
            .Select(day => dayFolders.Existing(day))
            .Where(names => names.Count > 1)
            .ToList();
        if (crowded.Count == 0)
            return null;

        return
            "Stopped before copying anything. More than one folder in the archive starts with the same date, " +
            "so offload cannot tell which one that day's pictures belong in:\n" +
            string.Concat(crowded.SelectMany(names => names).Select(name => $"  {name}\n")) +
            "Keep one folder per day: move the pictures together into one, or rename the other so that its " +
            "name no longer starts with the date.";
    }

    /// <summary>
    /// The size of the card's files that the archive does not seem to have yet, going by name and size:
    /// in the day's folder, in a folder inside it or, for a card run without a clock correction, in the
    /// folder of the day before or after.
    /// </summary>
    internal static long BytesStillToCopy(string archive, DayFolders dayFolders, CardContents card)
    {
        var innerFolders = new Dictionary<string, InnerFolders>();
        long needed = 0;
        foreach (var shot in card.Shots)
        {
            var dayFolder = Path.Combine(archive, dayFolders.NameFor(shot.Day));
            foreach (var file in shot.Files)
            {
                var name = file.ArchiveName("");
                var existing = new FileInfo(Path.Combine(dayFolder, name));
                if (existing.Exists && existing.Length == file.File.Length)
                    continue;

                if (!card.ClockCorrected && new[] { shot.Day.AddDays(1), shot.Day.AddDays(-1) }.Any(day =>
                        dayFolders.Existing(day) is [var neighbour]
                        && new FileInfo(Path.Combine(archive, neighbour, name)) is { Exists: true } filed
                        && filed.Length == file.File.Length))
                {
                    continue;
                }

                if (!innerFolders.TryGetValue(dayFolder, out var inside))
                    innerFolders[dayFolder] = inside = new InnerFolders(dayFolder);
                if (!inside.Find(name, file.File.Length).Any())
                    needed += file.File.Length;
            }
        }

        return needed;
    }

    private static string? CheckSpace(string archive, DayFolders dayFolders, CardContents card)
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

        var needed = BytesStillToCopy(archive, dayFolders, card);
        return needed <= free
            ? null
            : $"The archive drive is too full: {Report.Size(needed)} still has to be copied and only " +
              $"{Report.Size(free)} is free. Nothing was copied.";
    }
}
