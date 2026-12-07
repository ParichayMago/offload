namespace Offload;

/// <summary>Decides which files on a card are pictures, video or sound, and which are clutter.</summary>
internal static class FileKinds
{
    private static readonly HashSet<string> Stills = new(StringComparer.OrdinalIgnoreCase)
    {
        // Finished pictures
        ".jpg", ".jpeg", ".jpe", ".heic", ".heif", ".hif", ".avif", ".jxl", ".png", ".tif", ".tiff", ".webp",
        // Raw files
        ".3fr", ".arw", ".cr2", ".cr3", ".crw", ".dcr", ".dng", ".erf", ".fff", ".gpr", ".iiq", ".kdc", ".mef",
        ".mos", ".mrw", ".nef", ".nrw", ".orf", ".ori", ".pef", ".raf", ".raw", ".rw2", ".rwl", ".sr2", ".srf",
        ".srw", ".x3f",
    };

    private static readonly HashSet<string> VideoAndSound = new(StringComparer.OrdinalIgnoreCase)
    {
        ".3gp", ".avi", ".braw", ".crm", ".insv", ".lrv", ".m2ts", ".m4v", ".mkv", ".mov", ".mp4", ".mpg", ".mpeg",
        ".mts", ".mxf", ".r3d", ".wmv",
        ".aac", ".m4a", ".mp3", ".wav",
    };

    private static readonly HashSet<string> ClutterNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System Volume Information", "$RECYCLE.BIN", "lost+found", "Thumbs.db", "desktop.ini",
    };

    public static bool IsMedia(string extension) => Stills.Contains(extension) || VideoAndSound.Contains(extension);

    /// <summary>Pictures record the moment of capture inside the file; for video and sound we rely on the file time.</summary>
    public static bool MayHoldCaptureTime(string extension) => Stills.Contains(extension);

    /// <summary>
    /// Index files a camera keeps for its own use and rebuilds on a freshly formatted card: Canon's
    /// catalogue (DCIM/CANONMSC/M0100.CTG), Nikon's marker file, Sony's card label and image database.
    /// So are the preview frames a Sony keeps for its clips (PRIVATE/M4ROOT/THMBNL/C0001T01.JPG), which
    /// would otherwise pass for photos, and the two files it writes into PRIVATE/M4ROOT when it formats
    /// a card, its clip database MEDIAPRO.XML and STATUS.BIN.
    /// The list is kept to files that are certain to be this, so that anything else left behind is reported.
    /// </summary>
    public static bool IsCameraIndex(string relativePath)
    {
        var name = Path.GetFileName(relativePath);
        var extension = Path.GetExtension(name);
        var folders = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[..^1];
        return extension.Equals(".ctg", StringComparison.OrdinalIgnoreCase)
            || name.Equals("NIKON001.DSC", StringComparison.OrdinalIgnoreCase)
            || name.Equals("SONYCARD.IND", StringComparison.OrdinalIgnoreCase)
            || folders.Contains("AVF_INFO", StringComparer.OrdinalIgnoreCase)
            || (folders.Contains("THMBNL", StringComparer.OrdinalIgnoreCase)
                && extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase))
            || (folders is [.., var folder] && folder.Equals("M4ROOT", StringComparison.OrdinalIgnoreCase)
                && (name.Equals("MEDIAPRO.XML", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("STATUS.BIN", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Things computers leave on a card that never came from the camera. Dot-files matter most:
    /// macOS writes "._IMG_0001.JPG" next to every picture it touches, and those must not pass for photos.
    /// </summary>
    public static bool IsComputerClutter(string name) => name.StartsWith('.') || ClutterNames.Contains(name);
}
