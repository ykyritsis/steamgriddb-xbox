using System;
using System.Threading.Tasks;

using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace SteamGridDB.Xbox.Services.Artwork
{
    /// <summary>
    /// Converts downloaded artwork into an image the Xbox app can always display.
    /// </summary>
    /// <remarks>
    /// Sources return a mix of PNG, JPEG, WebP and ICO files, and not all of them are exactly square.
    /// Saving those bytes as-is under a .png name is what made some changes silently fail to show up in the Xbox app,
    /// so every image is decoded, centre-cropped to a square, scaled down if needed and re-encoded in the format the
    /// target file name implies.
    /// </remarks>
    public static class ArtworkImageConverter
    {
        public const uint DefaultMaxSize = 1024;

        // The Xbox app ignored a 128 px cover (a SteamGridDB icon) and kept its own artwork; covers it accepted were all
        // much larger, so small images are scaled up to at least this size
        public const uint MinimumSize = 512;

        /// <summary>Draws a badge over the bottom right of a square cover. Both are PNGs, the badge with transparency.</summary>
        public static async Task<IBuffer> AddBadgeAsync(IBuffer cover, IBuffer badge)
        {
            using (var coverStream = new InMemoryRandomAccessStream())
            using (var badgeStream = new InMemoryRandomAccessStream())
            using (var output = new InMemoryRandomAccessStream())
            {
                await coverStream.WriteAsync(cover);
                await badgeStream.WriteAsync(badge);
                coverStream.Seek(0);
                badgeStream.Seek(0);

                BitmapDecoder decoder = await BitmapDecoder.CreateAsync(coverStream);
                uint width = decoder.PixelWidth, height = decoder.PixelHeight, side = Math.Min(width, height) * 4 / 25, gap = side / 4;
                byte[] pixels = await GetPixelsAsync(decoder, width, height);
                byte[] mark = await GetPixelsAsync(await BitmapDecoder.CreateAsync(badgeStream), side, side);

                for (uint y = 0; y < side; y++)
                {
                    for (uint x = 0; x < side; x++)
                    {
                        uint from = (y * side + x) * 4, to = ((height - side - gap + y) * width + width - side - gap + x) * 4;
                        int alpha = mark[from + 3];

                        for (uint c = 0; c < 3; c++)
                        {
                            pixels[to + c] = (byte)((mark[from + c] * alpha + pixels[to + c] * (255 - alpha)) / 255);
                        }

                        pixels[to + 3] = (byte)Math.Max(pixels[to + 3], alpha);
                    }
                }

                BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, width, height, 96, 96, pixels);
                await encoder.FlushAsync();

                var buffer = new Windows.Storage.Streams.Buffer((uint)output.Size);
                output.Seek(0);

                return await output.ReadAsync(buffer, (uint)output.Size, InputStreamOptions.None);
            }
        }

        private static async Task<byte[]> GetPixelsAsync(BitmapDecoder decoder, uint width, uint height)
        {
            var size = new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant };

            return (await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, size, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
        }

        /// <param name="source">Raw downloaded image bytes.</param>
        /// <param name="asJpeg">Encode as JPEG instead of PNG (for target files with a .jpg extension).</param>
        /// <param name="maxSize">Maximum width/height of the output.</param>
        /// <param name="fromTop">How much of what a tall picture has too much goes off the top: half of it, unless the title is there.</param>
        /// <returns>Encoded square image.</returns>
        public static async Task<IBuffer> ToSquareImageAsync(IBuffer source, bool asJpeg, uint maxSize = DefaultMaxSize, double fromTop = 0.5)
        {
            using (var input = new InMemoryRandomAccessStream())
            {
                await input.WriteAsync(source);
                input.Seek(0);

                BitmapDecoder decoder = await BitmapDecoder.CreateAsync(input);

                // ICO files contain several sizes and the first frame is often the smallest one
                BitmapFrame frame = await decoder.GetFrameAsync(0);

                for (uint i = 1; i < decoder.FrameCount; i++)
                {
                    BitmapFrame candidate = await decoder.GetFrameAsync(i);

                    if (candidate.PixelWidth * candidate.PixelHeight > frame.PixelWidth * frame.PixelHeight)
                    {
                        frame = candidate;
                    }
                }

                uint width = frame.PixelWidth;
                uint height = frame.PixelHeight;
                uint side = Math.Min(width, height);
                uint target = Math.Max(Math.Min(side, maxSize), Math.Min(MinimumSize, maxSize));
                double scale = (double)target / side;
                uint scaledWidth = Math.Max(target, (uint)Math.Round(width * scale));
                uint scaledHeight = Math.Max(target, (uint)Math.Round(height * scale));

                // BitmapTransform scales first, then crops using bounds in the scaled coordinate space
                var transform = new BitmapTransform
                {
                    ScaledWidth = scaledWidth,
                    ScaledHeight = scaledHeight,
                    InterpolationMode = BitmapInterpolationMode.Fant,
                    Bounds = new BitmapBounds
                    {
                        X = (scaledWidth - target) / 2,
                        Y = (uint)((scaledHeight - target) * fromTop),
                        Width = target,
                        Height = target
                    }
                };

                PixelDataProvider pixels = await frame.GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Straight,
                    transform,
                    ExifOrientationMode.IgnoreExifOrientation,
                    ColorManagementMode.ColorManageToSRgb);

                using (var output = new InMemoryRandomAccessStream())
                {
                    BitmapEncoder encoder = await BitmapEncoder.CreateAsync(asJpeg ? BitmapEncoder.JpegEncoderId : BitmapEncoder.PngEncoderId, output);

                    encoder.SetPixelData(
                        BitmapPixelFormat.Bgra8,
                        asJpeg ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Straight,
                        target,
                        target,
                        96,
                        96,
                        pixels.DetachPixelData());

                    await encoder.FlushAsync();

                    var buffer = new Windows.Storage.Streams.Buffer((uint)output.Size);
                    output.Seek(0);

                    return await output.ReadAsync(buffer, (uint)output.Size, InputStreamOptions.None);
                }
            }
        }
    }
}
