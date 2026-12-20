using System;

namespace NordvikManager.Application.Helpers
{
    /// <summary>
    /// An image's width and height read from its header (PNG, GIF, JPEG, WebP, BMP), without
    /// decoding it: the shared layers have no imaging library (a browser-wasm host can't load one).
    /// </summary>
    public static class ImageSize
    {
        public static bool TryRead(byte[]? data, out int width, out int height)
        {
            width = height = 0;
            if (data == null || data.Length < 10)
                return false;

            var ok = IsPng(data) ? Png(data, out width, out height)
                : IsGif(data) ? Gif(data, out width, out height)
                : data[0] == 0xFF && data[1] == 0xD8 ? Jpeg(data, out width, out height)
                : IsWebP(data) ? WebP(data, out width, out height)
                : data[0] == (byte)'B' && data[1] == (byte)'M' ? Bmp(data, out width, out height)
                : false;
            if (!ok || width <= 0 || height <= 0)
            {
                width = height = 0;
                return false;
            }
            return true;
        }

        private static bool IsPng(byte[] d) =>
            d[0] == 0x89 && d[1] == (byte)'P' && d[2] == (byte)'N' && d[3] == (byte)'G';

        private static bool IsGif(byte[] d) =>
            d[0] == (byte)'G' && d[1] == (byte)'I' && d[2] == (byte)'F';

        private static bool IsWebP(byte[] d) =>
            d.Length >= 16 && d[0] == (byte)'R' && d[1] == (byte)'I' && d[2] == (byte)'F' && d[3] == (byte)'F'
            && d[8] == (byte)'W' && d[9] == (byte)'E' && d[10] == (byte)'B' && d[11] == (byte)'P';

        // IHDR comes first: width and height big-endian at 16 and 20.
        private static bool Png(byte[] d, out int w, out int h)
        {
            w = h = 0;
            if (d.Length < 24)
                return false;
            w = BigEndian32(d, 16);
            h = BigEndian32(d, 20);
            return true;
        }

        private static bool Gif(byte[] d, out int w, out int h)
        {
            w = d[6] | d[7] << 8;
            h = d[8] | d[9] << 8;
            return true;
        }

        // The first start-of-frame marker (SOF0..SOF15, but not DHT C4, JPG C8 or DAC CC) holds the size.
        private static bool Jpeg(byte[] d, out int w, out int h)
        {
            w = h = 0;
            var i = 2;
            while (i + 9 < d.Length)
            {
                if (d[i] != 0xFF)
                    return false;
                var marker = d[i + 1];
                if (marker == 0xFF)
                {
                    i++;
                    continue;
                }
                if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                {
                    i += 2;
                    continue;
                }
                var length = d[i + 2] << 8 | d[i + 3];
                if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    h = d[i + 5] << 8 | d[i + 6];
                    w = d[i + 7] << 8 | d[i + 8];
                    return true;
                }
                if (length < 2)
                    return false;
                i += 2 + length;
            }
            return false;
        }

        private static bool WebP(byte[] d, out int w, out int h)
        {
            w = h = 0;
            if (d.Length < 30)
                return false;
            var chunk = System.Text.Encoding.ASCII.GetString(d, 12, 4);
            switch (chunk)
            {
                case "VP8 ": // lossy: 14-bit sizes after the frame's start code
                    w = (d[26] | d[27] << 8) & 0x3FFF;
                    h = (d[28] | d[29] << 8) & 0x3FFF;
                    return true;
                case "VP8L": // lossless: 14 bits each, minus one, after the 0x2F signature
                    var bits = d[21] | d[22] << 8 | d[23] << 16 | d[24] << 24;
                    w = (bits & 0x3FFF) + 1;
                    h = (bits >> 14 & 0x3FFF) + 1;
                    return true;
                case "VP8X": // extended: 24-bit canvas sizes, minus one
                    w = (d[24] | d[25] << 8 | d[26] << 16) + 1;
                    h = (d[27] | d[28] << 8 | d[29] << 16) + 1;
                    return true;
                default:
                    return false;
            }
        }

        private static bool Bmp(byte[] d, out int w, out int h)
        {
            w = h = 0;
            if (d.Length < 26)
                return false;
            w = BitConverter.ToInt32(d, 18);
            h = Math.Abs(BitConverter.ToInt32(d, 22)); // negative: stored top-down
            return true;
        }

        private static int BigEndian32(byte[] d, int at) =>
            d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3];
    }
}
