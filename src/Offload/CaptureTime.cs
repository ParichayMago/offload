using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace Offload;

internal static class CaptureTime
{
    /// <summary>
    /// The moment the shutter fired, on the camera's own clock, as recorded inside the picture.
    /// Null when the file does not say, or cannot be understood.
    /// </summary>
    public static DateTime? Read(string path)
    {
        try
        {
            foreach (var exif in ImageMetadataReader.ReadMetadata(path).OfType<ExifSubIfdDirectory>())
            {
                if (exif.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var taken) && taken.Year > 1980)
                    return taken;
            }
        }
        catch (Exception)
        {
            // Whatever a damaged or unusual file does to the metadata reader, the caller falls back to the
            // file time. If the file is truly unreadable, the copy will say so.
        }

        return null;
    }
}
