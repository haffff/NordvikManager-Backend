using NordvikManager.Application.Helpers;

namespace NordvikManager.Application.UnitTests.Helpers
{
    public class ImageSizeTests
    {
        /// <summary>A PNG's signature and IHDR chunk: enough for the size.</summary>
        public static byte[] Png(int width, int height)
        {
            var data = new byte[33];
            new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(data, 0);
            BigEndian(width).CopyTo(data, 16);
            BigEndian(height).CopyTo(data, 20);
            return data;
        }

        private static byte[] BigEndian(int value) => new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };

        [Fact]
        public void Png_ReadsIhdr()
        {
            Assert.True(ImageSize.TryRead(Png(1920, 1080), out var w, out var h));
            Assert.Equal((1920, 1080), (w, h));
        }

        [Fact]
        public void Gif_ReadsTheScreenDescriptor()
        {
            var gif = new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a', 0x40, 0x01, 0xF0, 0x00, 0, 0, 0 };
            Assert.True(ImageSize.TryRead(gif, out var w, out var h));
            Assert.Equal((320, 240), (w, h));
        }

        [Fact]
        public void Jpeg_SkipsSegmentsUpToTheFrame()
        {
            var jpeg = new byte[]
            {
                0xFF, 0xD8,
                0xFF, 0xE0, 0x00, 0x06, 0x4A, 0x46, 0x49, 0x46, // APP0, 4 bytes of payload
                0xFF, 0xC4, 0x00, 0x04, 0x00, 0x00,             // DHT: not a frame, though in C0..CF
                0xFF, 0xC2, 0x00, 0x11, 0x08, 0x02, 0x58, 0x03, 0x20, 0x03, // progressive frame: 600 high, 800 wide
                0, 0, 0, 0, 0, 0, 0, 0, 0,
            };
            Assert.True(ImageSize.TryRead(jpeg, out var w, out var h));
            Assert.Equal((800, 600), (w, h));
        }

        private static byte[] WebP(string chunk, params (int At, byte Value)[] bytes)
        {
            var data = new byte[32];
            "RIFF"u8.ToArray().CopyTo(data, 0);
            "WEBP"u8.ToArray().CopyTo(data, 8);
            System.Text.Encoding.ASCII.GetBytes(chunk).CopyTo(data, 12);
            foreach (var (at, value) in bytes)
                data[at] = value;
            return data;
        }

        [Fact]
        public void WebP_ReadsLossyLosslessAndExtended()
        {
            // Lossy: 14-bit width and height at 26 and 28 (top bits are the scale).
            Assert.True(ImageSize.TryRead(WebP("VP8 ", (26, 0x00), (27, 0x04 | 0x40), (28, 0x00), (29, 0x03)), out var w, out var h));
            Assert.Equal((1024, 768), (w, h));

            // Lossless: width-1 in the low 14 bits, height-1 in the next 14.
            var bits = (500 - 1) | (300 - 1) << 14;
            Assert.True(ImageSize.TryRead(WebP("VP8L", (21, (byte)bits), (22, (byte)(bits >> 8)), (23, (byte)(bits >> 16)), (24, (byte)(bits >> 24))), out w, out h));
            Assert.Equal((500, 300), (w, h));

            // Extended: 24-bit width-1 and height-1 at 24 and 27.
            Assert.True(ImageSize.TryRead(WebP("VP8X", (24, 0x7F), (25, 0x0C), (27, 0x37), (28, 0x04)), out w, out h));
            Assert.Equal((3200, 1080), (w, h));
        }

        [Fact]
        public void Bmp_ReadsTheInfoHeader_TopDownToo()
        {
            var bmp = new byte[30];
            bmp[0] = (byte)'B';
            bmp[1] = (byte)'M';
            BitConverter.GetBytes(640).CopyTo(bmp, 18);
            BitConverter.GetBytes(-480).CopyTo(bmp, 22);
            Assert.True(ImageSize.TryRead(bmp, out var w, out var h));
            Assert.Equal((640, 480), (w, h));
        }

        [Theory]
        [InlineData(new byte[0])]
        [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 })]
        [InlineData(new byte[] { (byte)'{', (byte)'"', (byte)'a', (byte)'"', (byte)':', (byte)'1', (byte)'}', 0, 0, 0, 0 })]
        public void SomethingElse_IsNoImage(byte[] data) =>
            Assert.False(ImageSize.TryRead(data, out _, out _));

        [Fact]
        public void ATruncatedJpeg_IsNoImage() =>
            Assert.False(ImageSize.TryRead(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x40, 0, 0, 0, 0, 0, 0 }, out _, out _));

        [Fact]
        public void AZeroSize_IsNoImage() =>
            Assert.False(ImageSize.TryRead(Png(0, 100), out _, out _));
    }
}
