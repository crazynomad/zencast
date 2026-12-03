using System.IO.Compression;
using System.Text;

namespace Zencast.Core.Qr;

/// <summary>
/// Zero-dependency ISO/IEC 18004 QR code encoder (Byte mode, ECC-L, Version 1-5) with PNG rendering.
/// Compatible with netstandard2.0 and net8.0.
/// </summary>
public static class SimpleQrCode
{
    private readonly struct VersionSpec
    {
        public readonly int Version;
        public readonly int Size;
        public readonly int DataCodewords;
        public readonly int EcCodewords;
        public readonly int AlignCoord;

        public VersionSpec(int version, int size, int dataCodewords, int ecCodewords, int alignCoord)
        {
            Version = version;
            Size = size;
            DataCodewords = dataCodewords;
            EcCodewords = ecCodewords;
            AlignCoord = alignCoord;
        }
    }

    private static readonly VersionSpec[] Versions =
    {
        new(1, 21, 19, 7, -1),
        new(2, 25, 34, 10, 18),
        new(3, 29, 55, 15, 22),
        new(4, 33, 80, 20, 26),
        new(5, 37, 108, 26, 30)
    };

    // BCH(15, 5) format bits for ECC-L (01) with Mask 0 (000), XORed with 101010000010010
    private const int FormatBitsEccLMask0 = 0x77C4;

    private static readonly byte[] GfExp = new byte[512];
    private static readonly byte[] GfLog = new byte[256];

    static SimpleQrCode()
    {
        var x = 1;
        for (var i = 0; i < 255; i++)
        {
            GfExp[i] = (byte)x;
            GfLog[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0)
            {
                x ^= 0x11D;
            }
        }

        for (var i = 255; i < 512; i++)
        {
            GfExp[i] = GfExp[i - 255];
        }
    }

    public static bool[,] EncodeMatrix(string text)
    {
        if (text is null)
        {
            throw new ArgumentNullException(nameof(text));
        }

        var payload = Encoding.UTF8.GetBytes(text);
        VersionSpec? selected = null;
        foreach (var spec in Versions)
        {
            if (payload.Length <= spec.DataCodewords - 2)
            {
                selected = spec;
                break;
            }
        }

        if (selected is null)
        {
            throw new ArgumentException($"QR payload too long ({payload.Length} bytes, max 106 bytes).", nameof(text));
        }

        var specVal = selected.Value;
        var dataCodewords = BuildDataCodewords(payload, specVal.DataCodewords);
        var ecCodewords = ComputeReedSolomon(dataCodewords, specVal.EcCodewords);

        var totalCodewords = new byte[dataCodewords.Length + ecCodewords.Length];
        Buffer.BlockCopy(dataCodewords, 0, totalCodewords, 0, dataCodewords.Length);
        Buffer.BlockCopy(ecCodewords, 0, totalCodewords, dataCodewords.Length, ecCodewords.Length);

        var size = specVal.Size;
        var modules = new bool[size, size];
        var isFunction = new bool[size, size];

        DrawFunctionPatterns(modules, isFunction, specVal);
        DrawCodewords(modules, isFunction, totalCodewords);
        ApplyMask0(modules, isFunction);
        DrawFormatBits(modules, FormatBitsEccLMask0);

        return modules;
    }

    public static byte[] EncodeToPng(string text, int pixelsPerModule = 10, int quietZoneModules = 4)
    {
        if (pixelsPerModule < 1) pixelsPerModule = 1;
        if (quietZoneModules < 0) quietZoneModules = 0;

        var matrix = EncodeMatrix(text);
        var matrixSize = matrix.GetLength(0);
        var imgSize = (matrixSize + quietZoneModules * 2) * pixelsPerModule;

        var stride = 1 + imgSize; // 1 filter byte per row + 8-bit grayscale pixels
        var raw = new byte[stride * imgSize];

        for (var py = 0; py < imgSize; py++)
        {
            var rowOffset = py * stride;
            raw[rowOffset] = 0; // PNG filter type 0 (None)

            var my = py / pixelsPerModule - quietZoneModules;
            var inRow = my >= 0 && my < matrixSize;

            for (var px = 0; px < imgSize; px++)
            {
                var mx = px / pixelsPerModule - quietZoneModules;
                var isDark = inRow && mx >= 0 && mx < matrixSize && matrix[my, mx];
                raw[rowOffset + 1 + px] = isDark ? (byte)0x00 : (byte)0xFF;
            }
        }

        return BuildGrayscalePng(imgSize, imgSize, raw);
    }

    private static byte[] BuildDataCodewords(byte[] payload, int capacityBytes)
    {
        var bits = new List<int>(capacityBytes * 8);
        AppendBits(bits, 0b0100, 4); // Byte mode indicator
        AppendBits(bits, payload.Length, 8);
        foreach (var b in payload)
        {
            AppendBits(bits, b, 8);
        }

        var capacityBits = capacityBytes * 8;
        var terminatorLen = Math.Min(4, capacityBits - bits.Count);
        AppendBits(bits, 0, terminatorLen);

        while (bits.Count % 8 != 0)
        {
            bits.Add(0);
        }

        var result = new byte[capacityBytes];
        var byteIndex = 0;
        for (var i = 0; i < bits.Count; i += 8)
        {
            var val = 0;
            for (var j = 0; j < 8; j++)
            {
                val = (val << 1) | bits[i + j];
            }
            result[byteIndex++] = (byte)val;
        }

        var padToggle = true;
        while (byteIndex < capacityBytes)
        {
            result[byteIndex++] = padToggle ? (byte)0xEC : (byte)0x11;
            padToggle = !padToggle;
        }

        return result;
    }

    private static void AppendBits(List<int> bits, int value, int bitCount)
    {
        for (var i = bitCount - 1; i >= 0; i--)
        {
            bits.Add((value >> i) & 1);
        }
    }

    private static byte[] ComputeReedSolomon(byte[] data, int ecCount)
    {
        var gen = new byte[ecCount + 1];
        gen[0] = 1;
        for (var i = 0; i < ecCount; i++)
        {
            var next = new byte[ecCount + 1];
            var root = GfExp[i];
            for (var j = 0; j <= i; j++)
            {
                next[j] ^= gen[j];
                next[j + 1] ^= GfMul(gen[j], root);
            }
            gen = next;
        }

        var rem = new byte[ecCount];
        foreach (var d in data)
        {
            var factor = (byte)(d ^ rem[0]);
            for (var i = 0; i < ecCount - 1; i++)
            {
                rem[i] = (byte)(rem[i + 1] ^ GfMul(gen[i + 1], factor));
            }
            rem[ecCount - 1] = GfMul(gen[ecCount], factor);
        }

        return rem;
    }

    private static byte GfMul(byte a, byte b)
    {
        if (a == 0 || b == 0)
        {
            return 0;
        }

        return GfExp[GfLog[a] + GfLog[b]];
    }

    private static void DrawFunctionPatterns(bool[,] modules, bool[,] isFunction, VersionSpec spec)
    {
        var size = spec.Size;

        // Three Finder Patterns + Separators
        DrawFinder(modules, isFunction, 0, 0, size);
        DrawFinder(modules, isFunction, 0, size - 7, size);
        DrawFinder(modules, isFunction, size - 7, 0, size);

        // Alignment Pattern (Versions 2..5)
        if (spec.AlignCoord >= 0)
        {
            DrawAlignment(modules, isFunction, spec.AlignCoord, spec.AlignCoord);
        }

        // Timing Patterns
        for (var i = 8; i < size - 8; i++)
        {
            var dark = (i % 2) == 0;
            SetFunctionModule(modules, isFunction, 6, i, dark);
            SetFunctionModule(modules, isFunction, i, 6, dark);
        }

        // Dark Module
        SetFunctionModule(modules, isFunction, size - 8, 8, true);

        // Reserve Format Information areas
        for (var i = 0; i <= 8; i++)
        {
            if (i != 6)
            {
                isFunction[8, i] = true;
                isFunction[i, 8] = true;
            }
        }

        for (var i = size - 8; i < size; i++)
        {
            isFunction[8, i] = true;
        }

        for (var i = size - 7; i < size; i++)
        {
            isFunction[i, 8] = true;
        }
    }

    private static void DrawFinder(bool[,] modules, bool[,] isFunction, int top, int left, int size)
    {
        for (var dr = -1; dr <= 7; dr++)
        {
            for (var dc = -1; dc <= 7; dc++)
            {
                var r = top + dr;
                var c = left + dc;
                if (r < 0 || r >= size || c < 0 || c >= size)
                {
                    continue;
                }

                var isBorderOrCenter =
                    dr >= 0 && dr <= 6 && dc >= 0 && dc <= 6 &&
                    (dr == 0 || dr == 6 || dc == 0 || dc == 6 || (dr >= 2 && dr <= 4 && dc >= 2 && dc <= 4));
                SetFunctionModule(modules, isFunction, r, c, isBorderOrCenter);
            }
        }
    }

    private static void DrawAlignment(bool[,] modules, bool[,] isFunction, int centerR, int centerC)
    {
        for (var dr = -2; dr <= 2; dr++)
        {
            for (var dc = -2; dc <= 2; dc++)
            {
                var dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                SetFunctionModule(modules, isFunction, centerR + dr, centerC + dc, dist != 1);
            }
        }
    }

    private static void SetFunctionModule(bool[,] modules, bool[,] isFunction, int r, int c, bool dark)
    {
        modules[r, c] = dark;
        isFunction[r, c] = true;
    }

    private static void DrawCodewords(bool[,] modules, bool[,] isFunction, byte[] data)
    {
        var size = modules.GetLength(0);
        var bitIndex = 0;
        var totalBits = data.Length * 8;
        var upward = true;

        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5;
            }

            for (var vert = 0; vert < size; vert++)
            {
                var r = upward ? size - 1 - vert : vert;
                for (var j = 0; j < 2; j++)
                {
                    var c = right - j;
                    if (isFunction[r, c])
                    {
                        continue;
                    }

                    var dark = false;
                    if (bitIndex < totalBits)
                    {
                        dark = ((data[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                        bitIndex++;
                    }

                    modules[r, c] = dark;
                }
            }

            upward = !upward;
        }
    }

    private static void ApplyMask0(bool[,] modules, bool[,] isFunction)
    {
        var size = modules.GetLength(0);
        for (var r = 0; r < size; r++)
        {
            for (var c = 0; c < size; c++)
            {
                if (!isFunction[r, c] && ((r + c) % 2 == 0))
                {
                    modules[r, c] = !modules[r, c];
                }
            }
        }
    }

    private static void DrawFormatBits(bool[,] modules, int formatBits)
    {
        var size = modules.GetLength(0);

        for (var i = 0; i <= 5; i++)
        {
            modules[8, i] = ((formatBits >> (14 - i)) & 1) != 0;
        }
        modules[8, 7] = ((formatBits >> 8) & 1) != 0;
        modules[8, 8] = ((formatBits >> 7) & 1) != 0;
        modules[7, 8] = ((formatBits >> 6) & 1) != 0;
        for (var i = 0; i <= 5; i++)
        {
            modules[5 - i, 8] = ((formatBits >> (5 - i)) & 1) != 0;
        }

        for (var i = 0; i < 7; i++)
        {
            modules[size - 1 - i, 8] = ((formatBits >> (14 - i)) & 1) != 0;
        }
        for (var i = 0; i < 8; i++)
        {
            modules[8, size - 8 + i] = ((formatBits >> (7 - i)) & 1) != 0;
        }
    }

    private static byte[] BuildGrayscalePng(int width, int height, byte[] rawPixels)
    {
        byte[] zlibData;
        using (var zlibStream = new MemoryStream())
        {
            zlibStream.WriteByte(0x78);
            zlibStream.WriteByte(0x01);
            using (var deflate = new DeflateStream(zlibStream, CompressionLevel.Optimal, leaveOpen: true))
            {
                deflate.Write(rawPixels, 0, rawPixels.Length);
            }

            var adler = ComputeAdler32(rawPixels);
            WriteBigEndianUInt32(zlibStream, adler);
            zlibData = zlibStream.ToArray();
        }

        using var png = new MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);

        var ihdr = new byte[13];
        WriteBigEndianUInt32(ihdr, 0, (uint)width);
        WriteBigEndianUInt32(ihdr, 4, (uint)height);
        ihdr[8] = 8; // Bit depth
        ihdr[9] = 0; // Color type: Grayscale
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;

        WriteChunk(png, "IHDR", ihdr);
        WriteChunk(png, "IDAT", zlibData);
        WriteChunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        WriteBigEndianUInt32(output, (uint)data.Length);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes, 0, 4);
        if (data.Length > 0)
        {
            output.Write(data, 0, data.Length);
        }

        var crc = ComputeCrc32(typeBytes, data);
        WriteBigEndianUInt32(output, crc);
    }

    private static uint ComputeAdler32(byte[] data)
    {
        const uint mod = 65521;
        uint a = 1;
        uint b = 0;
        foreach (var d in data)
        {
            a = (a + d) % mod;
            b = (b + a) % mod;
        }
        return (b << 16) | a;
    }

    private static uint ComputeCrc32(byte[] typeBytes, byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        crc = UpdateCrc32(crc, typeBytes);
        crc = UpdateCrc32(crc, data);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint UpdateCrc32(uint crc, byte[] bytes)
    {
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }
        return crc;
    }

    private static void WriteBigEndianUInt32(Stream s, uint v)
    {
        s.WriteByte((byte)(v >> 24));
        s.WriteByte((byte)(v >> 16));
        s.WriteByte((byte)(v >> 8));
        s.WriteByte((byte)v);
    }

    private static void WriteBigEndianUInt32(byte[] buf, int offset, uint v)
    {
        buf[offset] = (byte)(v >> 24);
        buf[offset + 1] = (byte)(v >> 16);
        buf[offset + 2] = (byte)(v >> 8);
        buf[offset + 3] = (byte)v;
    }
}
