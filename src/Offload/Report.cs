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

    /// <summary>Prints what happened and the verdict.</summary>
    /// <returns>True when every file is proven to be in the archive.</returns>
    public static bool Write(
        TextWriter output, CardContents card, IReadOnlyList<FileResult> results, IReadOnlyList<ArchiveWarning> warnings)
    {
        WriteDays(output, results);
        WriteLeftBehind(output, card.LeftBehind);
        WriteWarnings(output, warnings);

        var problems = results
            .Where(r => r.Outcome == Outcome.Failed)
            .Select(r => $"{r.File.RelativePath}: {r.Problem}")
            .Concat(card.UnreadableFolders.Select(f => $"{f.RelativePath}: this folder could not be opened: {f.Reason}"))
            .ToList();

        output.WriteLine();
        if (problems.Count > 0)
        {
            var secured = results.Count(r => r.Outcome != Outcome.Failed);
            output.WriteLine($"DO NOT FORMAT THIS CARD. {(problems.Count == 1 ? "1 item is" : $"{Count(problems.Count)} items are")} not safely in the archive:");
            WriteList(output, problems);
            output.WriteLine(
                (secured > 0 ? $"The other {Files(secured)} {(secured == 1 ? "is" : "are")} in the archive and verified. " : "") +
                "Run the same command again to retry; nothing is copied twice.");
            return false;
        }

        var one = results.Count == 1;
        var proof = $"{(one ? "is" : "are")} in the archive, read back from there and matched against the card.";
        output.WriteLine(card.LeftBehind.Count == 0
            ? $"SAFE TO FORMAT. {(one ? "The 1 file" : $"All {Files(results.Count)}")} {proof}"
            : $"SAFE TO FORMAT, unless you want the {Files(card.LeftBehind.Count)} listed above that " +
              $"{(card.LeftBehind.Count == 1 ? "was" : "were")} not copied. " +
              $"{(one ? "The 1 other file" : $"All {Count(results.Count)} other files")} {proof}");
        return true;
    }

    private static void WriteDays(TextWriter output, IReadOnlyList<FileResult> results)
    {
        var days = results.GroupBy(r => r.Day).OrderBy(g => g.Key).ToList();
        if (days.Count == 0)
            return;

        var widest = days.Max(g => Files(g.Count()).Length);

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
            output.WriteLine($"  {Archiver.DayFolderName(day.Key)}   {Files(day.Count()).PadLeft(widest)}   {string.Join(", ", parts)}");
        }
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
