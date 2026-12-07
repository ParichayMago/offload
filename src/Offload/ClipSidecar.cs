using System.Xml;

namespace Offload;

/// <summary>
/// The XML file a Sony writes beside each clip (C0001M01.XML next to C0001.MP4). A clip does not name
/// its camera the way a picture does; this file does, in a line such as
/// &lt;Device manufacturer="Sony" modelName="ILCE-7M4" serialNo="04817733"/&gt;.
/// </summary>
internal static class ClipSidecar
{
    /// <summary>The camera model the file names, or null when it names none or cannot be understood.</summary>
    public static string? ReadCamera(string path)
    {
        try
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Device"
                    && reader.GetAttribute("modelName") is { } model && !string.IsNullOrWhiteSpace(model))
                {
                    return model.Trim();
                }
            }
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
        {
            // Only the camera's name in the report is lost; the file is copied with its clip all the same.
        }

        return null;
    }
}
