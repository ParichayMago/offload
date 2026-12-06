using System.Diagnostics;

namespace Offload;

/// <summary>A single line at the bottom of the terminal that is rewritten in place while work goes on.</summary>
internal sealed class StatusLine
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    private readonly TextWriter? _out;
    private readonly Stopwatch _sinceLast = Stopwatch.StartNew();
    private bool _shown;

    /// <param name="output">Null to show nothing, as when the output goes to a file.</param>
    public StatusLine(TextWriter? output) => _out = output;

    public void Show(Func<string> text)
    {
        if (_out is null || (_shown && _sinceLast.Elapsed < Interval))
            return;

        var width = Width();
        var line = text();
        if (line.Length > width)
            line = line[..(width - 3)] + "...";
        _out.Write('\r' + line.PadRight(width));
        _out.Flush();
        _shown = true;
        _sinceLast.Restart();
    }

    public void Clear()
    {
        if (!_shown)
            return;

        _out!.Write('\r' + new string(' ', Width()) + '\r');
        _out.Flush();
        _shown = false;
    }

    private static int Width()
    {
        try
        {
            return Math.Max(20, Console.WindowWidth - 1);
        }
        catch (IOException)
        {
            return 79;
        }
    }
}
