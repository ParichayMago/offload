using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace Offload;

/// <summary>
/// What a picture records inside itself about how it was taken. A raw file and the JPEG the camera
/// made of the same exposure say the same; pictures from two camera bodies do not.
/// </summary>
/// <param name="Taken">The moment the shutter fired, on the camera's own clock.</param>
/// <param name="Camera">The camera model, when the file names it.</param>
/// <param name="BodyNumber">The serial number of the camera body, when the file gives it.</param>
internal sealed record Capture(DateTime Taken, string? Camera, string? BodyNumber)
{
    /// <summary>Null when the file does not say when it was taken, or cannot be understood.</summary>
    public static Capture? Read(string path)
    {
        try
        {
            var metadata = ImageMetadataReader.ReadMetadata(path);
            foreach (var exif in metadata.OfType<ExifSubIfdDirectory>())
            {
                if (exif.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var taken) && taken.Year > 1980)
                {
                    return new Capture(
                        taken,
                        Text(metadata.OfType<ExifIfd0Directory>().FirstOrDefault()?.GetString(ExifDirectoryBase.TagModel)),
                        Text(exif.GetString(ExifDirectoryBase.TagBodySerialNumber)));
                }
            }
        }
        catch (Exception)
        {
            // Whatever a damaged or unusual file does to the metadata reader, the caller manages without:
            // the day falls back to the file time, and the file counts as a picture of its own. If the
            // file is truly unreadable, the copy will say so.
        }

        return null;
    }

    /// <summary>
    /// True when both were taken at the same moment and nothing they say about the camera differs.
    /// Two bodies can fire in the same second, and one body can start again at the same file number
    /// on a fresh card, so it takes both.
    /// </summary>
    public bool IsSamePictureAs(Capture other) =>
        Taken == other.Taken && !Differ(Camera, other.Camera) && !Differ(BodyNumber, other.BodyNumber);

    private static bool Differ(string? one, string? other) =>
        one is not null && other is not null && !one.Equals(other, StringComparison.Ordinal);

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
