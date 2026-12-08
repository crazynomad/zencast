using System.Net;

namespace Zencast.Core.Player;

public readonly struct ImageInspectionResult
{
    public ImageInspectionResult(int width, int height, int exifRotationDegrees, string format)
    {
        Width = width;
        Height = height;
        ExifRotationDegrees = exifRotationDegrees;
        Format = format;
    }

    public int Width { get; }
    public int Height { get; }
    public int ExifRotationDegrees { get; }
    public string Format { get; }
}

/// <summary>
/// Zero-dependency DLNA image media detector, image dimension/EXIF orientation parser, and canvas fitter.
/// </summary>
public static class MediaImageInspector
{
    private static readonly string[] ImageExtensions =
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp"
    };

    private static readonly string[] NonImageExtensions =
    {
        ".mp4", ".m3u8", ".m3u", ".mkv", ".flv", ".ts", ".webm", ".mpd", ".mov", ".avi",
        ".mp3", ".aac", ".flac", ".wav", ".ogg", ".m4a"
    };

    public static bool IsImageContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var raw = contentType!;
        var semi = raw.IndexOf(';');
        var mime = (semi >= 0 ? raw.Substring(0, semi) : raw).Trim().ToLowerInvariant();
        return mime == "image/jpeg"
               || mime == "image/jpg"
               || mime == "image/png"
               || mime == "image/webp"
               || mime == "image/gif"
               || mime == "image/bmp"
               || mime == "image/x-ms-bmp";
    }

    public static bool IsLikelyImage(string? metadataXml, string? url, string? contentType = null)
    {
        if (IsImageContentType(contentType))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(metadataXml))
        {
            var meta = metadataXml!;
            var decoded = meta.IndexOf("&lt;", StringComparison.OrdinalIgnoreCase) >= 0
                ? WebUtility.HtmlDecode(meta)
                : meta;
            if (decoded.IndexOf("object.item.imageItem", StringComparison.OrdinalIgnoreCase) >= 0 ||
                decoded.IndexOf("http-get:*:image/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }

        var path = ExtractPathLower(url);
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        foreach (var ext in ImageExtensions)
        {
            if (path!.EndsWith(ext, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static bool NeedsContentTypeProbe(string? metadataXml, string? url)
    {
        if (IsLikelyImage(metadataXml, url))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(metadataXml))
        {
            var meta = metadataXml!;
            var decoded = meta.IndexOf("&lt;", StringComparison.OrdinalIgnoreCase) >= 0
                ? WebUtility.HtmlDecode(meta)
                : meta;
            if (decoded.IndexOf("object.item.videoItem", StringComparison.OrdinalIgnoreCase) >= 0 ||
                decoded.IndexOf("object.item.audioItem", StringComparison.OrdinalIgnoreCase) >= 0 ||
                decoded.IndexOf("http-get:*:video/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                decoded.IndexOf("http-get:*:audio/", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }
        }

        var path = ExtractPathLower(url);
        if (!string.IsNullOrEmpty(path))
        {
            foreach (var ext in NonImageExtensions)
            {
                if (path!.EndsWith(ext, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        return !string.IsNullOrWhiteSpace(url);
    }

    public static string GuessFileExtension(string? contentType, string? url)
    {
        if (!string.IsNullOrWhiteSpace(contentType))
        {
            var semi = contentType!.IndexOf(';');
            var mime = (semi >= 0 ? contentType.Substring(0, semi) : contentType).Trim().ToLowerInvariant();
            switch (mime)
            {
                case "image/png":
                    return ".png";
                case "image/webp":
                    return ".webp";
                case "image/gif":
                    return ".gif";
                case "image/bmp":
                case "image/x-ms-bmp":
                    return ".bmp";
                case "image/jpeg":
                case "image/jpg":
                    return ".jpg";
            }
        }

        var path = ExtractPathLower(url);
        if (!string.IsNullOrEmpty(path))
        {
            if (path!.EndsWith(".png", StringComparison.Ordinal)) return ".png";
            if (path.EndsWith(".webp", StringComparison.Ordinal)) return ".webp";
            if (path.EndsWith(".gif", StringComparison.Ordinal)) return ".gif";
            if (path.EndsWith(".bmp", StringComparison.Ordinal)) return ".bmp";
        }

        return ".jpg";
    }

    public static ImageInspectionResult InspectImageBytes(byte[] data)
    {
        if (data is null || data.Length < 10)
        {
            return new ImageInspectionResult(0, 0, 0, "unknown");
        }

        // PNG: 8-byte signature + IHDR chunk (width at 16..19, height at 20..23 big-endian)
        if (data.Length >= 24 &&
            data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
            data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
        {
            var w = (int)ReadUInt32BE(data, 16);
            var h = (int)ReadUInt32BE(data, 20);
            return new ImageInspectionResult(w, h, 0, "png");
        }

        // GIF: "GIF87a" / "GIF89a" + little-endian width/height at 6..9
        if (data.Length >= 10 &&
            data[0] == (byte)'G' && data[1] == (byte)'I' && data[2] == (byte)'F')
        {
            var w = ReadUInt16LE(data, 6);
            var h = ReadUInt16LE(data, 8);
            return new ImageInspectionResult(w, h, 0, "gif");
        }

        // BMP: "BM" + DIB header width/height at 18..25
        if (data.Length >= 26 && data[0] == (byte)'B' && data[1] == (byte)'M')
        {
            var w = ReadInt32LE(data, 18);
            var h = Math.Abs(ReadInt32LE(data, 22));
            return new ImageInspectionResult(Math.Max(0, w), Math.Max(0, h), 0, "bmp");
        }

        // WebP: RIFF....WEBP
        if (data.Length >= 30 &&
            data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F' &&
            data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P')
        {
            return ParseWebP(data);
        }

        // JPEG: SOI (FF D8)
        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8)
        {
            return ParseJpeg(data);
        }

        return new ImageInspectionResult(0, 0, 0, "unknown");
    }

    public static (int ViewWidth, int ViewHeight) ComputeFittedBox(
        int imageWidth,
        int imageHeight,
        int rotationDegrees,
        int canvasWidth,
        int canvasHeight)
    {
        if (canvasWidth <= 0) canvasWidth = 1920;
        if (canvasHeight <= 0) canvasHeight = 1080;

        if (imageWidth <= 0 || imageHeight <= 0)
        {
            return (canvasWidth, canvasHeight);
        }

        var norm = ((rotationDegrees % 360) + 360) % 360;
        var swap = norm == 90 || norm == 270;
        var visualW = swap ? imageHeight : imageWidth;
        var visualH = swap ? imageWidth : imageHeight;

        var scale = Math.Min((double)canvasWidth / visualW, (double)canvasHeight / visualH);
        var viewW = Math.Max(1, (int)Math.Round(imageWidth * scale));
        var viewH = Math.Max(1, (int)Math.Round(imageHeight * scale));
        return (viewW, viewH);
    }

    private static ImageInspectionResult ParseWebP(byte[] data)
    {
        // VP8X (extended): flags + 24-bit width-1 at 24..26, height-1 at 27..29
        if (data[12] == (byte)'V' && data[13] == (byte)'P' && data[14] == (byte)'8' && data[15] == (byte)'X' &&
            data.Length >= 30)
        {
            var w = 1 + (data[24] | (data[25] << 8) | (data[26] << 16));
            var h = 1 + (data[27] | (data[28] << 8) | (data[29] << 16));
            return new ImageInspectionResult(w, h, 0, "webp");
        }

        // VP8 (lossy)
        if (data[12] == (byte)'V' && data[13] == (byte)'P' && data[14] == (byte)'8' && data[15] == (byte)' ' &&
            data.Length >= 30 && data[23] == 0x9D && data[24] == 0x01 && data[25] == 0x2A)
        {
            var w = ReadUInt16LE(data, 26) & 0x3FFF;
            var h = ReadUInt16LE(data, 28) & 0x3FFF;
            return new ImageInspectionResult(w, h, 0, "webp");
        }

        // VP8L (lossless)
        if (data[12] == (byte)'V' && data[13] == (byte)'P' && data[14] == (byte)'8' && data[15] == (byte)'L' &&
            data.Length >= 25 && data[20] == 0x2F)
        {
            var b0 = data[21];
            var b1 = data[22];
            var b2 = data[23];
            var b3 = data[24];
            var w = 1 + (((b1 & 0x3F) << 8) | b0);
            var h = 1 + (((b3 & 0x0F) << 10) | (b2 << 2) | ((b1 & 0xC0) >> 6));
            return new ImageInspectionResult(w, h, 0, "webp");
        }

        return new ImageInspectionResult(0, 0, 0, "webp");
    }

    private static ImageInspectionResult ParseJpeg(byte[] data)
    {
        var width = 0;
        var height = 0;
        var exifRotation = 0;
        var pos = 2;

        while (pos + 1 < data.Length)
        {
            while (pos < data.Length && data[pos] != 0xFF)
            {
                pos++;
            }

            while (pos < data.Length && data[pos] == 0xFF)
            {
                pos++;
            }

            if (pos >= data.Length)
            {
                break;
            }

            var marker = data[pos++];

            // Standalone markers (TEM, RST0..RST7, SOI, EOI)
            if (marker == 0x00 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD9))
            {
                if (marker == 0xD9) break; // EOI
                continue;
            }

            // SOS (Start of Scan) begins compressed entropy-coded data
            if (marker == 0xDA)
            {
                break;
            }

            if (pos + 1 >= data.Length)
            {
                break;
            }

            var segmentLen = (data[pos] << 8) | data[pos + 1];
            if (segmentLen < 2 || pos + segmentLen > data.Length)
            {
                break;
            }

            var payloadStart = pos + 2;
            var payloadLen = segmentLen - 2;

            // APP1 Exif
            if (marker == 0xE1 && exifRotation == 0 && payloadLen >= 14 &&
                data[payloadStart] == (byte)'E' && data[payloadStart + 1] == (byte)'x' &&
                data[payloadStart + 2] == (byte)'i' && data[payloadStart + 3] == (byte)'f' &&
                data[payloadStart + 4] == 0 && data[payloadStart + 5] == 0)
            {
                exifRotation = ParseExifOrientationDegrees(data, payloadStart + 6, payloadLen - 6);
            }

            // SOF0..SOF3 (Baseline/Extended/Progressive/Lossless)
            if ((marker == 0xC0 || marker == 0xC1 || marker == 0xC2 || marker == 0xC3) && payloadLen >= 5)
            {
                height = (data[payloadStart + 1] << 8) | data[payloadStart + 2];
                width = (data[payloadStart + 3] << 8) | data[payloadStart + 4];
                if (exifRotation != 0 || marker == 0xC0)
                {
                    break;
                }
            }

            pos += segmentLen;
        }

        return new ImageInspectionResult(width, height, exifRotation, "jpeg");
    }

    private static int ParseExifOrientationDegrees(byte[] data, int tiffOffset, int length)
    {
        if (length < 8 || tiffOffset + length > data.Length)
        {
            return 0;
        }

        bool littleEndian;
        if (data[tiffOffset] == (byte)'I' && data[tiffOffset + 1] == (byte)'I')
        {
            littleEndian = true;
        }
        else if (data[tiffOffset] == (byte)'M' && data[tiffOffset + 1] == (byte)'M')
        {
            littleEndian = false;
        }
        else
        {
            return 0;
        }

        var magic = ReadUInt16(data, tiffOffset + 2, littleEndian);
        if (magic != 0x002A)
        {
            return 0;
        }

        var ifdOffset = (int)ReadUInt32(data, tiffOffset + 4, littleEndian);
        if (ifdOffset < 8 || ifdOffset + 2 > length)
        {
            return 0;
        }

        var ifdPos = tiffOffset + ifdOffset;
        var entryCount = ReadUInt16(data, ifdPos, littleEndian);
        var entriesStart = ifdPos + 2;

        for (var i = 0; i < entryCount; i++)
        {
            var entryPos = entriesStart + i * 12;
            if (entryPos + 12 > tiffOffset + length)
            {
                break;
            }

            var tag = ReadUInt16(data, entryPos, littleEndian);
            if (tag == 0x0112)
            {
                var orientation = ReadUInt16(data, entryPos + 8, littleEndian);
                return orientation switch
                {
                    3 => 180,
                    6 => 90,
                    8 => 270,
                    _ => 0
                };
            }
        }

        return 0;
    }

    private static string? ExtractPathLower(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return uri.AbsolutePath.ToLowerInvariant();
        }

        var q = url!.IndexOf('?');
        var noQuery = q >= 0 ? url.Substring(0, q) : url;
        return noQuery.Trim().ToLowerInvariant();
    }

    private static int ReadUInt16(byte[] data, int offset, bool littleEndian) =>
        littleEndian
            ? data[offset] | (data[offset + 1] << 8)
            : (data[offset] << 8) | data[offset + 1];

    private static int ReadUInt16LE(byte[] data, int offset) =>
        data[offset] | (data[offset + 1] << 8);

    private static uint ReadUInt32(byte[] data, int offset, bool littleEndian) =>
        littleEndian
            ? (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24))
            : (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);

    private static uint ReadUInt32BE(byte[] data, int offset) =>
        (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);

    private static int ReadInt32LE(byte[] data, int offset) =>
        data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24);
}
