namespace OniSave.Assets;

/// <summary>
/// Decodes Unity <c>Texture2D</c> pixel buffers (DXT1/BC1, DXT5/BC3, RGBA32, RGB24) into BGRA32.
/// </summary>
public static class DxtDecoder
{
    public const int FormatRgb24 = 3;
    public const int FormatRgba32 = 4;
    public const int FormatArgb32 = 5;
    public const int FormatDxt1 = 10;
    public const int FormatDxt5 = 12;

    public static bool IsSupported(int format) =>
        format is FormatDxt1 or FormatDxt5 or FormatRgba32 or FormatArgb32 or FormatRgb24;

    public static int Mip0ByteLength(int width, int height, int format) => format switch
    {
        FormatDxt1 => Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * 8,
        FormatDxt5 => Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * 16,
        FormatRgba32 or FormatArgb32 => width * height * 4,
        FormatRgb24 => width * height * 3,
        _ => 0,
    };

    public static byte[] Decode(ReadOnlySpan<byte> source, int width, int height, int format)
    {
        if (width <= 0 || height <= 0 || (long)width * height > 64_000_000L)
        {
            return [];
        }

        var pixels = new byte[width * height * 4];
        switch (format)
        {
            case FormatDxt1:
            case FormatDxt5:
                DecodeDxt(source, pixels, width, height, format == FormatDxt5);
                break;
            case FormatRgba32:
                for (int i = 0; i + 3 < source.Length && i + 3 < pixels.Length; i += 4)
                {
                    pixels[i] = source[i + 2];
                    pixels[i + 1] = source[i + 1];
                    pixels[i + 2] = source[i];
                    pixels[i + 3] = source[i + 3];
                }
                break;
            case FormatArgb32:
                for (int i = 0; i + 3 < source.Length && i + 3 < pixels.Length; i += 4)
                {
                    pixels[i] = source[i + 3];
                    pixels[i + 1] = source[i + 2];
                    pixels[i + 2] = source[i + 1];
                    pixels[i + 3] = source[i];
                }
                break;
            case FormatRgb24:
                for (int s = 0, d = 0; s + 2 < source.Length && d + 3 < pixels.Length; s += 3, d += 4)
                {
                    pixels[d] = source[s + 2];
                    pixels[d + 1] = source[s + 1];
                    pixels[d + 2] = source[s];
                    pixels[d + 3] = 255;
                }
                break;
        }

        return pixels;
    }

    private static void DecodeDxt(ReadOnlySpan<byte> source, byte[] pixels, int width, int height, bool isBc3)
    {
        int blocksX = Math.Max(1, (width + 3) / 4);
        int blocksY = Math.Max(1, (height + 3) / 4);
        int blockBytes = isBc3 ? 16 : 8;
        for (int by = 0; by < blocksY; by++)
        {
            for (int bx = 0; bx < blocksX; bx++)
            {
                int at = ((by * blocksX) + bx) * blockBytes;
                if (at + blockBytes > source.Length)
                {
                    return;
                }

                if (isBc3)
                {
                    DecodeBc3(source.Slice(at, 16), pixels, width, height, bx * 4, by * 4);
                }
                else
                {
                    DecodeBc1(source.Slice(at, 8), pixels, width, height, bx * 4, by * 4, writeAlpha: true);
                }
            }
        }
    }

    private static void DecodeBc3(ReadOnlySpan<byte> block, byte[] pixels, int width, int height, int x, int y)
    {
        byte a0 = block[0];
        byte a1 = block[1];
        Span<byte> alpha = stackalloc byte[8];
        alpha[0] = a0;
        alpha[1] = a1;
        if (a0 > a1)
        {
            alpha[2] = (byte)((6 * a0 + a1) / 7);
            alpha[3] = (byte)((5 * a0 + 2 * a1) / 7);
            alpha[4] = (byte)((4 * a0 + 3 * a1) / 7);
            alpha[5] = (byte)((3 * a0 + 4 * a1) / 7);
            alpha[6] = (byte)((2 * a0 + 5 * a1) / 7);
            alpha[7] = (byte)((a0 + 6 * a1) / 7);
        }
        else
        {
            alpha[2] = (byte)((4 * a0 + a1) / 5);
            alpha[3] = (byte)((3 * a0 + 2 * a1) / 5);
            alpha[4] = (byte)((2 * a0 + 3 * a1) / 5);
            alpha[5] = (byte)((a0 + 4 * a1) / 5);
            alpha[6] = 0;
            alpha[7] = 255;
        }

        ulong indices = 0;
        for (int i = 0; i < 6; i++)
        {
            indices |= (ulong)block[2 + i] << (8 * i);
        }

        DecodeBc1(block[8..], pixels, width, height, x, y, writeAlpha: false);
        for (int py = 0; py < 4; py++)
        {
            int dstY = y + py;
            if (dstY >= height)
            {
                break;
            }

            for (int px = 0; px < 4; px++)
            {
                int dstX = x + px;
                if (dstX >= width)
                {
                    break;
                }

                int index = (int)((indices >> (3 * ((py * 4) + px))) & 7);
                pixels[(((dstY * width) + dstX) * 4) + 3] = alpha[index];
            }
        }
    }

    private static void DecodeBc1(ReadOnlySpan<byte> block, byte[] pixels, int width, int height, int x, int y, bool writeAlpha)
    {
        int c0 = block[0] | (block[1] << 8);
        int c1 = block[2] | (block[3] << 8);
        Span<byte> red = stackalloc byte[4];
        Span<byte> green = stackalloc byte[4];
        Span<byte> blue = stackalloc byte[4];
        ExpandRgb565(c0, out red[0], out green[0], out blue[0]);
        ExpandRgb565(c1, out red[1], out green[1], out blue[1]);
        if (c0 > c1 || !writeAlpha)
        {
            red[2] = (byte)((2 * red[0] + red[1]) / 3);
            green[2] = (byte)((2 * green[0] + green[1]) / 3);
            blue[2] = (byte)((2 * blue[0] + blue[1]) / 3);
            red[3] = (byte)((red[0] + 2 * red[1]) / 3);
            green[3] = (byte)((green[0] + 2 * green[1]) / 3);
            blue[3] = (byte)((blue[0] + 2 * blue[1]) / 3);
        }
        else
        {
            red[2] = (byte)((red[0] + red[1]) / 2);
            green[2] = (byte)((green[0] + green[1]) / 2);
            blue[2] = (byte)((blue[0] + blue[1]) / 2);
            red[3] = 0;
            green[3] = 0;
            blue[3] = 0;
        }

        uint bits = BitConverter.ToUInt32(block[4..]);
        for (int py = 0; py < 4; py++)
        {
            int dstY = y + py;
            if (dstY >= height)
            {
                break;
            }

            for (int px = 0; px < 4; px++)
            {
                int dstX = x + px;
                if (dstX >= width)
                {
                    break;
                }

                int index = (int)((bits >> (2 * ((py * 4) + px))) & 3);
                int pixel = ((dstY * width) + dstX) * 4;
                pixels[pixel] = blue[index];
                pixels[pixel + 1] = green[index];
                pixels[pixel + 2] = red[index];
                if (writeAlpha)
                {
                    pixels[pixel + 3] = index == 3 && c0 <= c1 ? (byte)0 : (byte)255;
                }
            }
        }
    }

    private static void ExpandRgb565(int packed, out byte red, out byte green, out byte blue)
    {
        int r = (packed >> 11) & 31;
        int g = (packed >> 5) & 63;
        int b = packed & 31;
        red = (byte)((r << 3) | (r >> 2));
        green = (byte)((g << 2) | (g >> 4));
        blue = (byte)((b << 3) | (b >> 2));
    }
}
