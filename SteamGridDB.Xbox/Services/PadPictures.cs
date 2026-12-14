using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace SteamGridDB.Xbox.Services
{
    /// <summary>Photos of controllers the player chose, for those the widget has none of. Kept by the controller's name, so two of the same share one.</summary>
    public static class PadPictures
    {
        private static readonly string folder = Path.Combine(ApplicationData.Current.LocalFolder.Path, "ControllerPictures");

        private static string FileFor(string name)
        {
            string plain = name.ToLowerInvariant(), file = Regex.Replace(plain, "[^a-z0-9]+", "-");

            // A name in another script leaves nothing but the dash, so its letters go in as numbers
            if (plain.Any(c => c > 127))
            {
                file += string.Concat(plain.Where(c => c > 127).Take(24).Select(c => ((int)c).ToString("x4")));
            }

            return Path.Combine(folder, file + ".png");
        }

        public static bool HasOwn(string name) => File.Exists(FileFor(name));

        /// <summary>Where the picture is, or null when there is none: the player's own first, then the widget's.</summary>
        public static Uri Find(string name, string art)
        {
            string own = FileFor(name);

            return File.Exists(own) ? new Uri("ms-appdata:///local/ControllerPictures/" + Path.GetFileName(own) + "?" + File.GetLastWriteTimeUtc(own).Ticks)
                : string.IsNullOrEmpty(art) ? null : new Uri("ms-appx:///Assets/Pads/" + art + ".png");
        }

        public static void Forget(string name) => File.Delete(FileFor(name));

        /// <summary>Lets the player pick a photo, takes off its plain background and keeps it. False when nothing was picked.</summary>
        public static async Task<bool> ChooseAsync(string name)
        {
            FileOpenPicker picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.PicturesLibrary };

            foreach (string extension in new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif" })
            {
                picker.FileTypeFilter.Add(extension);
            }

            StorageFile file = await picker.PickSingleFileAsync();

            if (file == null)
            {
                return false;
            }

            using (IRandomAccessStream source = await file.OpenReadAsync())
            {
                await SaveAsync(source, FileFor(name));
            }

            return true;
        }

        private static async Task SaveAsync(IRandomAccessStream source, string path)
        {
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(source);
            double scale = Math.Min(1, 480.0 / Math.Max(decoder.OrientedPixelWidth, decoder.OrientedPixelHeight));
            BitmapTransform transform = new BitmapTransform
            {
                ScaledWidth = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale)),
                ScaledHeight = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale)),
                InterpolationMode = BitmapInterpolationMode.Fant
            };
            PixelDataProvider data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
            byte[] pixels = data.DetachPixelData();
            // A photo taken sideways comes out turned
            bool turned = decoder.OrientedPixelWidth != decoder.PixelWidth;
            int width = (int)(turned ? transform.ScaledHeight : transform.ScaledWidth), height = (int)(turned ? transform.ScaledWidth : transform.ScaledHeight);
            int[] box = await Task.Run(() => Cutout.Clear(pixels, width, height));
            byte[] cut = new byte[box[2] * box[3] * 4];

            for (int y = 0; y < box[3]; y++)
            {
                System.Buffer.BlockCopy(pixels, ((box[1] + y) * width + box[0]) * 4, cut, y * box[2] * 4, box[2] * 4);
            }

            using (InMemoryRandomAccessStream result = new InMemoryRandomAccessStream())
            {
                BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, result);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (uint)box[2], (uint)box[3], 96, 96, cut);
                await encoder.FlushAsync();

                byte[] png = new byte[result.Size];
                result.Seek(0);
                await result.ReadAsync(png.AsBuffer(), (uint)png.Length, InputStreamOptions.None);
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(path + ".tmp", png);
                File.Delete(path);
                File.Move(path + ".tmp", path);
            }
        }
    }
}
