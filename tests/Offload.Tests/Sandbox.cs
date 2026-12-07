using System.Buffers.Binary;
using System.Text;

namespace Offload.Tests;

/// <summary>
/// A throwaway card and archive. They live in build/test-cards inside the project, never elsewhere on
/// the disk, and are removed when the test ends. Keep the files put on them small.
/// </summary>
internal sealed class Sandbox : IDisposable
{
    private readonly string _root = Path.Combine(TestCardsFolder(), Guid.NewGuid().ToString("N"));
    private int _seed;

    public Sandbox()
    {
        Card = Path.Combine(_root, "card");
        Archive = Path.Combine(_root, "archive");
        Directory.CreateDirectory(Card);
        Directory.CreateDirectory(Archive);
    }

    public string Card { get; }
    public string Archive { get; }

    public string InArchive(params string[] parts) => Path.Combine(parts.Prepend(Archive).ToArray());

    /// <summary>Every file and folder on the card, as paths relative to it with forward slashes.</summary>
    public string[] CardListing() => Directory
        .EnumerateFileSystemEntries(Card, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(Card, f).Replace('\\', '/'))
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>Every picture and clip in the archive, as paths relative to it with forward slashes.</summary>
    /// <param name="inPulledArchive">Lists the archive that <see cref="DropArchive"/> took away.</param>
    public string[] ArchiveListing(bool inPulledArchive = false) => Listing(inPulledArchive ? Archive + "-pulled" : Archive);

    private static string[] Listing(string archive) => Directory
        .EnumerateFiles(archive, "*", SearchOption.AllDirectories)
        .Where(f => Path.GetFileName(f) is not (ChecksumList.FileName or ArchiveSettings.FileName or ArchiveTurn.FileName))
        .Select(f => Path.GetRelativePath(archive, f).Replace('\\', '/'))
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>Puts a file of unique random bytes on the card and returns its bytes.</summary>
    public byte[] OnCard(string relativePath, DateTime modified, int size = 5000)
    {
        var bytes = new byte[size];
        new Random(++_seed).NextBytes(bytes);
        return OnCard(relativePath, modified, bytes);
    }

    public byte[] OnCard(string relativePath, DateTime modified, byte[] bytes) =>
        Put(Path.Combine(Card, relativePath), modified, bytes);

    public static byte[] Put(string path, DateTime modified, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTime(path, modified);
        return bytes;
    }

    public void MakeUnreadable(string relativePath) => MakeUnreadableAt(Path.Combine(Card, relativePath));

    public static void MakeUnreadableAt(string path)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.None);
    }

    /// <summary>Lets nothing be added to or removed from a folder, or allows it again.</summary>
    public static void Freeze(string folder, bool frozen = true)
    {
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(
                folder, UnixFileMode.UserRead | UnixFileMode.UserExecute | (frozen ? UnixFileMode.None : UnixFileMode.UserWrite));
    }

    /// <summary>Swaps in an empty card, as when the next card goes into the reader.</summary>
    public void NextCard()
    {
        Directory.Delete(Card, recursive: true);
        Directory.CreateDirectory(Card);
    }

    /// <summary>Takes the card out of the reader while it is in use.</summary>
    /// <param name="leavingItsFolder">Some systems keep the folder a card appears under, empty, when the card goes.</param>
    public void PullCard(bool leavingItsFolder = false)
    {
        Directory.Move(Card, Card + "-pulled");
        if (leavingItsFolder)
            Directory.CreateDirectory(Card);
    }

    public void PutCardBack() => PutBack(Card);

    /// <summary>Takes the archive drive away while it is in use.</summary>
    /// <param name="leavingItsFolder">Some systems keep the folder a drive appears under, empty, when the drive goes.</param>
    public void DropArchive(bool leavingItsFolder = false)
    {
        Directory.Move(Archive, Archive + "-pulled");
        if (leavingItsFolder)
            Directory.CreateDirectory(Archive);
    }

    public void BringArchiveBack() => PutBack(Archive);

    private static void PutBack(string folder)
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder);
        Directory.Move(folder + "-pulled", folder);
    }

    public (int ExitCode, string Output) Offload(params string[] extraArgs)
    {
        var output = new StringWriter();
        var exitCode = Program.Run(new[] { Card, Archive }.Concat(extraArgs).ToArray(), output);
        return (exitCode, output.ToString());
    }

    /// <summary>The smallest JPEG that says when it was taken and, if wanted, by which camera body.</summary>
    public static byte[] JpegTakenAt(DateTime taken, string? camera = null, string? bodyNumber = null)
    {
        var tiff = Tiff(taken, camera, bodyNumber);
        var jpeg = new MemoryStream();
        jpeg.Write(new byte[] { 0xFF, 0xD8, 0xFF, 0xE1 });
        var length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)(2 + 6 + tiff.Length));
        jpeg.Write(length);
        jpeg.Write("Exif\0\0"u8);
        jpeg.Write(tiff);
        jpeg.Write(new byte[] { 0xFF, 0xD9 });
        return jpeg.ToArray();
    }

    /// <summary>The smallest raw file that says the same: like most raw formats, a TIFF.</summary>
    public static byte[] RawTakenAt(DateTime taken, string? camera = null, string? bodyNumber = null) =>
        Tiff(taken, camera, bodyNumber);

    /// <summary>A TIFF header, the main IFD (camera model, pointer to the Exif IFD), the Exif IFD, then the texts.</summary>
    private static byte[] Tiff(DateTime taken, string? camera, string? bodyNumber)
    {
        const ushort Model = 0x0110, ExifIfd = 0x8769, DateTimeOriginal = 0x9003, BodySerialNumber = 0xA431;

        var main = new List<(ushort Tag, string? Text)>();
        if (camera is not null)
            main.Add((Model, camera));
        main.Add((ExifIfd, null));

        var exif = new List<(ushort Tag, string? Text)> { (DateTimeOriginal, taken.ToString("yyyy:MM:dd HH:mm:ss")) };
        if (bodyNumber is not null)
            exif.Add((BodySerialNumber, bodyNumber));

        var exifAt = 8 + IfdSize(main.Count);
        var texts = new MemoryStream();
        var textsAt = exifAt + IfdSize(exif.Count);

        var tiff = new byte[textsAt];
        "II*\0"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8);
        WriteIfd(tiff.AsSpan(8), main);
        WriteIfd(tiff.AsSpan(exifAt), exif);
        return tiff.Concat(texts.ToArray()).ToArray();

        static int IfdSize(int entries) => 2 + (12 * entries) + 4;

        void WriteIfd(Span<byte> at, List<(ushort Tag, string? Text)> entries)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(at, (ushort)entries.Count);
            at = at[2..];
            foreach (var (tag, text) in entries)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(at, tag);
                if (text is null)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(at[2..], 4);
                    BinaryPrimitives.WriteUInt32LittleEndian(at[4..], 1);
                    BinaryPrimitives.WriteUInt32LittleEndian(at[8..], (uint)exifAt);
                }
                else
                {
                    var ascii = Encoding.ASCII.GetBytes(text + "\0");
                    BinaryPrimitives.WriteUInt16LittleEndian(at[2..], 2);
                    BinaryPrimitives.WriteUInt32LittleEndian(at[4..], (uint)ascii.Length);

                    // A text of up to four bytes sits in the entry itself; a longer one after the IFDs.
                    if (ascii.Length <= 4)
                    {
                        ascii.CopyTo(at[8..]);
                    }
                    else
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(at[8..], (uint)(textsAt + texts.Length));
                        texts.Write(ascii);
                    }
                }

                at = at[12..];
            }
        }
    }

    private static string TestCardsFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Directory.Build.props")))
            folder = folder.Parent ?? throw new InvalidOperationException("The tests must run from inside the project folder.");
        return Path.Combine(folder.FullName, "build", "test-cards");
    }

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Tests that lock a file or folder must not stop the clean-up.
            foreach (var entry in Directory.EnumerateFileSystemEntries(_root, "*", new EnumerationOptions
                     {
                         RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true,
                     }))
            {
                File.SetUnixFileMode(entry, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        Directory.Delete(_root, recursive: true);
    }
}
