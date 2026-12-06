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
    /// Things computers leave on a card that never came from the camera. Dot-files matter most:
    /// macOS writes "._IMG_0001.JPG" next to every picture it touches, and those must not pass for photos.
    /// </summary>
    public static bool IsComputerClutter(string name) => name.StartsWith('.') || ClutterNames.Contains(name);
}
