namespace Offload;

/// <param name="DayStarts">Null when not given; the archive's own setting then decides.</param>
internal sealed record Options(string Card, string Archive, TimeSpan? DayStarts)
{
    public const string Usage = """
        offload copies a camera card into your photo archive, one folder per shooting day,
        then reads every copy back and tells you whether the card is safe to format.

        Usage:
          offload <card> <archive> [--day-starts HH:MM]

          <card>      The card, or any folder to copy from, for example /media/you/EOS_DIGITAL or E:\
          <archive>   Your archive folder. Day folders such as 2026-06-13 are created inside it.
                      A camera card is refused here, in case the two are given the wrong way round.

        Options:
          --day-starts HH:MM   When a new shooting day begins. With --day-starts 04:00, pictures taken
                               after midnight at a reception stay in the wedding day's folder.
                               Give it the first time you use an archive; the archive remembers it
                               from then on. Without it, a new archive changes days at midnight.
          -h, --help           Show this help.

        Nothing on the card is changed and nothing in the archive is overwritten. Run the same
        command again at any time: files already in the archive are checked, not copied twice.
        """;

    /// <returns>The options, or null with <paramref name="error"/> set. Both are null when help was asked for.</returns>
    public static Options? Parse(IReadOnlyList<string> args, out string? error)
    {
        error = null;
        var folders = new List<string>();
        TimeSpan? dayStarts = null;

        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "-h" or "--help":
                    return null;

                case "--day-starts":
                    if (++i >= args.Count || !ArchiveSettings.TryParseTimeOfDay(args[i], out var time))
                    {
                        error = "--day-starts needs a time of day such as 04:00.";
                        return null;
                    }

                    dayStarts = time;
                    break;

                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    error = $"Unknown option {option}.";
                    return null;

                default:
                    folders.Add(args[i]);
                    break;
            }
        }

        if (folders.Count != 2)
        {
            error = "Give two folders: the card to copy from, then the archive to copy into.";
            return null;
        }

        return new Options(Path.GetFullPath(folders[0]), Path.GetFullPath(folders[1]), dayStarts);
    }
}
