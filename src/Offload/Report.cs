using System.Globalization;

namespace Offload;

internal static class Report
{
    private const int LongestList = 20;

    public static string Count(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    public static string Files(long n) => n == 1 ? "1 file" : $"{Count(n)} files";

    public static string Size(long bytes) => bytes switch
    {
        >= 1_000_000_000 => (bytes / 1e9).ToString("0.0", CultureInfo.InvariantCulture) + " GB",
        >= 1_000_000 => (bytes / 1e6).ToString("0", CultureInfo.InvariantCulture) + " MB",
        >= 1_000 => (bytes / 1e3).ToString("0", CultureInfo.InvariantCulture) + " KB",
        _ => $"{bytes} bytes",
    };

    /// <summary>Says what was done about the unfinished copies an earlier run left behind.</summary>
    public static void WriteUnfinishedCopies(TextWriter output, IReadOnlyList<UnfinishedCopy> found)
    {
        var removed = found.Where(c => c.NotRemoved is null).ToList();
        if (removed.Count > 0)
        {
            output.WriteLine(
                $"Removed {(removed.Count == 1 ? "1 unfinished copy" : $"{Count(removed.Count)} unfinished copies")} " +
                $"that a run cut short had left in the archive ({Size(removed.Sum(c => c.Length))}):");
            WriteList(output, removed.Select(c => c.ArchivePath).ToList());
        }

        var stuck = found.Where(c => c.NotRemoved is not null).ToList();
        if (stuck.Count > 0)
        {
            output.WriteLine(
                $"{(stuck.Count == 1 ? "1 unfinished copy" : $"{Count(stuck.Count)} unfinished copies")} that a run cut short " +
                $"had left in the archive could not be removed and {(stuck.Count == 1 ? "is" : "are")} still there:");
            WriteList(output, stuck.Select(c => $"{c.ArchivePath}: {c.NotRemoved}").ToList());
        }

        if (found.Count > 0)
            output.WriteLine();
    }

    /// <summary>
    /// Names the files a run that was cut short never finished and that no run has brought in since.
    /// </summary>
    /// <param name="stillMissing">Relative to the archive folder.</param>
    public static void WriteStillMissing(TextWriter output, IReadOnlyList<string> stillMissing, bool afterOtherLines = true)
    {
        if (stillMissing.Count == 0)
            return;

        if (afterOtherLines)
            output.WriteLine();
        output.WriteLine(
            $"{Files(stillMissing.Count)} that a run cut short was copying " +
            $"{(stillMissing.Count == 1 ? "is" : "are")} still not in the archive:");
        WriteList(output, stillMissing);
        output.WriteLine("If the card that run was copying has not been run again since, run it again.");
    }

    /// <summary>
    /// Names the photos, clips and sound files that are empty on the card. The owner has to hear of them
    /// before formatting: recovery software can only work on a card that is still as it was.
    /// </summary>
    private static void WriteEmpty(TextWriter output, IReadOnlyList<CardFile> empty, bool afterOtherLines)
    {
        if (empty.Count == 0)
            return;

        var one = empty.Count == 1;
        if (afterOtherLines)
            output.WriteLine();
        output.WriteLine(
            $"EMPTY ON THE CARD. {(one ? "1 file has nothing in it" : $"{Count(empty.Count)} files have nothing in them")} " +
            $"(0 bytes), so there was nothing of {(one ? "it" : "them")} to copy:");
        WriteList(output, empty.Select(f => f.RelativePath).ToList());
        output.WriteLine(
            "The camera did not finish writing a file like this, or the card is damaged. Recovery software can sometimes " +
            "get it back, but only from a card that has not been formatted or written to since.");
    }

    /// <summary>Prints what happened and the verdict.</summary>
    /// <param name="redated">Archive files whose impossible date was replaced by the card's.</param>
    /// <param name="stopped">Set when the run ended before the last file.</param>
    /// <param name="stillMissing">See <see cref="WriteStillMissing"/>.</param>
    /// <returns>True when every file is proven to be in the archive and none on the card is empty.</returns>
    public static bool Write(
        TextWriter output, CardContents card, IReadOnlyList<FileResult> results, IReadOnlyList<ArchiveWarning> warnings,
        IReadOnlyList<string> redated, EarlyStop? stopped, IReadOnlyList<string>? stillMissing = null)
    {
        stillMissing ??= Array.Empty<string>();
        var somethingAbove = results.Count > 0 || warnings.Count > 0 || redated.Count > 0
            || (stopped is null && card.LeftBehind.Count > 0);
        var empty = card.Empty.Count;

        WriteDays(output, results);
        WriteFoundInside(output, results);
        WriteFoundUnderAnotherDay(output, results);
        WriteRenamed(output, results);
        WriteSecondCopies(output, results, card.ClockCorrected);
        WriteRedated(output, redated);
        if (stopped is null)
            WriteLeftBehind(output, card.LeftBehind);
        WriteWarnings(output, warnings);
        WriteStillMissing(output, stillMissing, afterOtherLines: somethingAbove);
        WriteEmpty(output, card.Empty, afterOtherLines: somethingAbove || stillMissing.Count > 0);

        var problems = results
            .Where(r => r.Outcome == Outcome.Failed)
            .Select(r => $"{r.File.RelativePath}: {r.Problem}")
            .Concat(card.UnreadableFolders.Select(f => $"{f.RelativePath}: this folder could not be opened: {f.Reason}"))
            .ToList();

        var secured = results.Count(r => r.Outcome != Outcome.Failed);

        if (stopped is not null)
        {
            if (somethingAbove || stillMissing.Count > 0 || empty > 0)
                output.WriteLine();
            WriteStopped(output, card, stopped, secured, problems);
            return false;
        }

        output.WriteLine();
        if (problems.Count > 0)
        {
            output.WriteLine($"DO NOT FORMAT THIS CARD. {(problems.Count == 1 ? "1 item is" : $"{Count(problems.Count)} items are")} not safely in the archive:");
            WriteList(output, problems);
            output.WriteLine(
                (secured > 0 ? $"The other {Files(secured)} {(secured == 1 ? "is" : "are")} in the archive and verified. " : "") +
                "Run the same command again to retry; nothing is copied twice.");
            return false;
        }

        var one = results.Count == 1;
        var proof = $"{(one ? "is" : "are")} in the archive, read back from there and matched against the card.";
        if (empty > 0)
        {
            // Everything that could be copied is safe, but formatting would end any chance of getting the rest back.
            output.WriteLine(
                $"DO NOT FORMAT THIS CARD YET. The empty {(empty == 1 ? "file" : "files")} listed above can only be recovered " +
                "from the card as it is now.");
            if (results.Count > 0)
                output.WriteLine(
                    $"{(one ? "The 1 other file" : $"All {Count(results.Count)} other files")} {proof}" +
                    (card.LeftBehind.Count == 0 ? ""
                        : $" The {Files(card.LeftBehind.Count)} listed above that {(card.LeftBehind.Count == 1 ? "was" : "were")} " +
                          $"not copied {(card.LeftBehind.Count == 1 ? "is" : "are")} not in it."));
            return false;
        }

        output.WriteLine(card.LeftBehind.Count == 0
            ? $"SAFE TO FORMAT. {(one ? "The 1 file" : $"All {Files(results.Count)}")} {proof}"
            : $"SAFE TO FORMAT, unless you want the {Files(card.LeftBehind.Count)} listed above that " +
              $"{(card.LeftBehind.Count == 1 ? "was" : "were")} not copied. " +
              $"{(one ? "The 1 other file" : $"All {Count(results.Count)} other files")} {proof}");
        return true;
    }

    /// <param name="secured">How many files were proven to be in the archive before the run stopped.</param>
    /// <param name="earlierProblems">What had gone wrong by then.</param>
    private static void WriteStopped(
        TextWriter output, CardContents card, EarlyStop stopped, int secured, IReadOnlyList<string> earlierProblems)
    {
        var archiveGone = stopped.Reason == StopReason.ArchiveGone;
        var total = card.FileCount;
        var toDo = total - secured;

        switch (stopped.Reason)
        {
            case StopReason.ArchiveGone:
                output.WriteLine("Stopped: the archive is gone. DO NOT FORMAT THIS CARD.");
                output.WriteLine(
                    $"The archive was no longer at {stopped.Folder} when the copy reached {stopped.At!.RelativePath}. " +
                    "Check that its drive is still connected.");
                break;

            case StopReason.CardGone:
                output.WriteLine("Stopped: the card is gone. DO NOT FORMAT THIS CARD.");
                output.WriteLine(
                    $"{stopped.Folder} could no longer be read when the copy reached {stopped.At!.RelativePath}. " +
                    "The card or its reader has probably come unplugged.");
                break;

            default:
                output.WriteLine("Stopped before finishing. DO NOT FORMAT THIS CARD.");
                break;
        }

        output.WriteLine(secured == 0
            ? "The copy had not got through any of the card's files yet: " +
              $"{(total == 1 ? "its 1 file is" : $"all {Count(total)} are")} still to do."
            : $"The copy got through {Count(secured)} of the card's {Files(total)}: " +
              (archiveGone
                  ? $"{(secured == 1 ? "it was" : "they were")} in the archive and verified before it went. "
                  : $"{(secured == 1 ? "it is" : "they are")} in the archive and verified. ") +
              $"The other {Count(toDo)} {(toDo == 1 ? "is" : "are")} still to do.");

        if (earlierProblems.Count > 0)
        {
            var before = stopped.Reason switch
            {
                StopReason.ArchiveGone => "Before the archive went",
                StopReason.CardGone => "Before the card went",
                _ => "Before it was stopped",
            };
            output.WriteLine(
                $"{before}, {(earlierProblems.Count == 1 ? "1 item" : $"{Count(earlierProblems.Count)} items")} could not be copied:");
            WriteList(output, earlierProblems);
        }

        var first = stopped.Reason switch
        {
            StopReason.ArchiveGone => "Bring the archive back and run",
            StopReason.CardGone => "Put the card back in and run",
            _ => "Run",
        };
        output.WriteLine($"{first} the same command again to carry on; files already in the archive are not copied twice.");
    }

    private static void WriteDays(TextWriter output, IReadOnlyList<FileResult> results)
    {
        var days = results.GroupBy(r => r.Day).OrderBy(g => g.Key).ToList();
        if (days.Count == 0)
            return;

        var widest = days.Max(g => Files(g.Count()).Length);
        var longestName = days.Max(g => g.First().Folder.Length);

        foreach (var day in days)
        {
            var parts = new List<string>();
            void Add(Outcome outcome, string label)
            {
                var n = day.Count(r => r.Outcome == outcome);
                if (n > 0)
                    parts.Add($"{Count(n)} {label}");
            }

            Add(Outcome.Copied, "copied");
            Add(Outcome.AlreadyArchived, "already in the archive");
            Add(Outcome.Failed, "FAILED");
            output.WriteLine(
                $"  {day.First().Folder.PadRight(longestName)}   {Files(day.Count()).PadLeft(widest)}   {string.Join(", ", parts)}");
        }
    }

    /// <summary>
    /// Says where the files are that were not copied because a folder inside the day's folder already
    /// holds them, so that nobody throws such a folder away thinking the pictures are beside it.
    /// </summary>
    private static void WriteFoundInside(TextWriter output, IReadOnlyList<FileResult> results)
    {
        var folders = results
            .Where(r => r.Inside is not null)
            .GroupBy(r => Path.Combine(r.Folder, r.Inside!))
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (folders.Count == 0)
            return;

        output.WriteLine();
        output.WriteLine(
            "Already in the archive in a folder inside the day's folder, so not copied again " +
            $"({Files(folders.Sum(g => g.Count()))}):");
        WriteList(output, folders.Select(g => $"{g.Key}: {Files(g.Count())}").ToList());
    }

    /// <summary>
    /// Names every file that sits in the archive under another name than it has on the card. Runs of
    /// consecutive numbers are given as a range, so that a second camera body's card stays readable.
    /// </summary>
    private static void WriteRenamed(TextWriter output, IReadOnlyList<FileResult> results)
    {
        var renamed = results
            .Where(r => r.ArchivePath is not null && Path.GetFileName(r.ArchivePath) != r.Source.ArchiveName(""))
            .Select(r => new Renamed(r))
            .ToList();
        if (renamed.Count == 0)
            return;

        output.WriteLine();
        output.WriteLine(
            "Stored under a different name from the card's, because that name was already taken in the day's folder " +
            $"({Files(renamed.Count)}):");

        var runs = new List<List<Renamed>>();
        foreach (var series in renamed.GroupBy(r => r.Series))
        {
            Renamed? previous = null;
            foreach (var file in series.OrderBy(r => r.Number))
            {
                if (previous?.Number is { } before && file.Number == before + 1)
                    runs[^1].Add(file);
                else
                    runs.Add(new List<Renamed> { file });
                previous = file;
            }
        }

        foreach (var run in runs.OrderBy(r => r[0].Day).ThenBy(r => r[0].CardName, StringComparer.OrdinalIgnoreCase))
        {
            var (first, last) = (run[0], run[^1]);
            output.WriteLine(run.Count == 1
                ? $"  {first.CardName} is in {first.Folder} as {first.ArchiveName}"
                : $"  {first.CardName} to {last.CardName} are in {first.Folder} as {first.ArchiveName} to {last.ArchiveName} " +
                  $"({Files(run.Count)})");
        }
    }

    private sealed class Renamed
    {
        public Renamed(FileResult result)
        {
            var source = result.Source;
            Day = result.Day;
            Folder = result.Folder;
            CardName = source.ArchiveName("");
            ArchiveName = Path.GetFileName(result.ArchivePath!);

            // IMG_0001 is "IMG_" and the number 1; files alike in everything but that number form a series.
            var head = source.Head;
            var digitsFrom = head.Length;
            while (digitsFrom > 0 && char.IsAsciiDigit(head[digitsFrom - 1]))
                digitsFrom--;
            var digits = head.Length - digitsFrom;
            Number = digits is > 0 and <= 18 ? long.Parse(head[digitsFrom..], CultureInfo.InvariantCulture) : null;

            var counter = ArchiveName[head.Length..^(source.Tail.Length + source.Extension.Length)];
            Series = Number is null
                ? (Day, CardName, 0, "", "", "")
                : (Day, head[..digitsFrom], digits, counter, source.Tail, source.Extension);
        }

        public DateOnly Day { get; }
        public string CardName { get; }
        public string ArchiveName { get; }
        public long? Number { get; }
        public (DateOnly, string, int, string, string, string) Series { get; }
        public string Folder { get; }
    }

    /// <summary>
    /// Says which files were found under the day before or after the one this run worked out, so that
    /// a run that was not given the clock correction an earlier one had does not pass unnoticed.
    /// </summary>
    private static void WriteFoundUnderAnotherDay(TextWriter output, IReadOnlyList<FileResult> results)
    {
        var elsewhere = results.Where(r => r.InsteadOf is not null && r.ArchivePath is not null).ToList();
        if (elsewhere.Count == 0)
            return;

        var one = elsewhere.Count == 1;
        output.WriteLine();
        output.WriteLine(
            $"Found in the folder of a neighbouring day, where an earlier run filed {(one ? "it" : "them")}, " +
            $"and left there ({Files(elsewhere.Count)}):");
        WriteList(output, elsewhere.Select(r => $"{InArchive(r)}, not {r.InsteadOf}").ToList());
        output.WriteLine(
            $"By the camera's own clock {(one ? "it belongs" : "they belong")} under the other day. " +
            "If that run was given --clock, give it on every run of this card.");
    }

    /// <summary>
    /// Names the files that the archive holds under two days, as runs of one card with and without a
    /// clock correction leave them, since only the owner can delete one of the two.
    /// </summary>
    /// <param name="clockCorrected">True when this run had a correction, which says which of the two is filed rightly.</param>
    private static void WriteSecondCopies(TextWriter output, IReadOnlyList<FileResult> results, bool clockCorrected)
    {
        var twice = results.Where(r => r.SecondCopy is not null && r.ArchivePath is not null).ToList();
        if (twice.Count == 0)
            return;

        var one = twice.Count == 1;
        output.WriteLine();
        if (clockCorrected)
        {
            output.WriteLine(
                "Filed by the corrected clock, but also still in the folder of the day the camera's own clock gave " +
                $"({Files(twice.Count)}):");
            WriteList(output, twice.Select(r => $"{r.SecondCopy} is a second copy of {InArchive(r)}").ToList());
            output.WriteLine(
                $"An earlier run without this --clock put {(one ? "it" : "them")} there. offload never deletes from the archive; " +
                $"delete the second {(one ? "copy" : "copies")} yourself.");
            return;
        }

        output.WriteLine($"In the archive twice, under two days ({Files(twice.Count)}):");
        WriteList(output, twice.Select(r => $"{InArchive(r)} and {r.SecondCopy} are the same file").ToList());
        output.WriteLine(
            "Runs of this card with and without --clock file pictures taken near the change of day under different days. " +
            "offload never deletes from the archive; " +
            $"delete the {(one ? "copy" : "copies")} under the wrong day yourself.");
    }

    /// <summary>Where a file is in the archive, relative to the archive folder.</summary>
    private static string InArchive(FileResult result) =>
        Path.Combine(
            result.Inside is null ? result.Folder : Path.Combine(result.Folder, result.Inside),
            Path.GetFileName(result.ArchivePath!));

    private static void WriteRedated(TextWriter output, IReadOnlyList<string> redated)
    {
        if (redated.Count == 0)
            return;

        output.WriteLine();
        output.WriteLine(
            $"Gave {Files(redated.Count)} in the archive the date {(redated.Count == 1 ? "it has" : "they have")} on the card. " +
            $"{(redated.Count == 1 ? "It was" : "They were")} dated before 1980, " +
            "which is what a copy cut short by a pulled card could leave behind:");
        WriteList(output, redated);
    }

    private static void WriteLeftBehind(TextWriter output, IReadOnlyList<CardFile> leftBehind)
    {
        if (leftBehind.Count == 0)
            return;

        output.WriteLine();
        output.WriteLine(leftBehind.Count == 1
            ? "Not copied, because it is not a photo, video or sound file (1 file):"
            : $"Not copied, because they are not photos, video or sound ({Files(leftBehind.Count)}):");
        WriteList(output, leftBehind.Select(f => f.RelativePath).ToList());
    }

    private static void WriteWarnings(TextWriter output, IReadOnlyList<ArchiveWarning> warnings)
    {
        if (warnings.Count == 0)
            return;

        output.WriteLine();
        output.WriteLine(warnings.Count == 1
            ? "CHECK YOUR ARCHIVE. 1 file in it is not as it should be:"
            : $"CHECK YOUR ARCHIVE. {Count(warnings.Count)} files in it are not as they should be:");
        WriteList(output, warnings.Select(Describe).ToList());
    }

    private static string Describe(ArchiveWarning warning)
    {
        const string UnlessEdited = "Unless you edited it yourself, it has gone bad.";
        const string NotOnThisCard = "It was a different picture from the one with this name on the card, so this card cannot";

        var path = warning.ArchivePath;
        var cardCopy = warning.CardCopyName;
        var besideIt = cardCopy is null ? "" : $" The card's file is beside it as {cardCopy}.";

        return warning.Suspicion switch
        {
            Suspicion.ChangedCopyOfCardFile =>
                $"{path} has changed since it was copied from this card. {UnlessEdited}" +
                (cardCopy is null ? "" : $" A good copy from the card is beside it as {cardCopy}."),

            Suspicion.ChangedAndNotOnThisCard =>
                $"{path} has changed since it was copied into the archive. {UnlessEdited} {NotOnThisCard} replace it.",

            Suspicion.SameSizeButNoRecord =>
                $"{path} has the same name and size as a file on this card but different contents, and no checksum " +
                $"was recorded for it. If it was copied from this card, it has gone bad.{besideIt}",

            Suspicion.MissingCopyOfCardFile =>
                $"{path} was missing from the archive." +
                (cardCopy is null ? ""
                    : cardCopy == Path.GetFileName(path) ? " It has been copied from this card again."
                    : $" The card's file is now in the archive as {cardCopy}."),

            Suspicion.MissingAndNotOnThisCard =>
                $"{path} is missing from the archive. {NotOnThisCard} put it back.",

            _ => $"{path} could not be read ({warning.Reason}), so it could not be compared with the card.{besideIt}",
        };
    }

    private static void WriteList(TextWriter output, IReadOnlyList<string> lines)
    {
        foreach (var line in lines.Take(LongestList))
            output.WriteLine("  " + line);
        if (lines.Count > LongestList)
            output.WriteLine($"  and {Count(lines.Count - LongestList)} more");
    }
}
