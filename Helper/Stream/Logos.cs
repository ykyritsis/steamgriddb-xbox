using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

using Microsoft.Win32;

using TaskWidget.Agent;

namespace LibraryManager.Stream
{
    /// <summary>The logos of Moonlight and the Xbox app, taken from the programs on this device. Each returns a file name in the art folder, or null.</summary>
    internal static class Logos
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint PrivateExtractIcons(string file, int index, int w, int h, IntPtr[] icons, uint[] ids, uint count, uint flags);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);

        public static string OfProgram(string path, string art)
        {
            var icons = new IntPtr[1];
            try
            {
                if (PrivateExtractIcons(path, 0, 128, 128, icons, new uint[1], 1, 0) != 1 || icons[0] == IntPtr.Zero) return null;
                Directory.CreateDirectory(art);
                using (var icon = Icon.FromHandle(icons[0]))
                using (var picture = icon.ToBitmap()) picture.Save(Path.Combine(art, "logo-moonlight.png"), ImageFormat.Png);
                return "logo-moonlight.png";
            }
            catch (Exception ex) { return Kept(art, "logo-moonlight.png", ex); }   // the tab may be showing it
            finally { if (icons[0] != IntPtr.Zero) DestroyIcon(icons[0]); }
        }

        public static string OfXboxApp(string art)
        {
            try
            {
                using (var packages = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                {
                    var name = packages == null ? null : packages.GetSubKeyNames().FirstOrDefault(n => Regex.IsMatch(n, @"^Microsoft\.GamingApp_[\d.]+_(x64|arm64|neutral)__"));
                    if (name == null) return null;
                    using (var package = packages.OpenSubKey(name))
                    {
                        var assets = Path.Combine(package.GetValue("PackageRootFolder") as string ?? "", "Assets");
                        var logo = Directory.GetFiles(assets, "Xbox_AppList*.png").Where(f => f.IndexOf("contrast", StringComparison.OrdinalIgnoreCase) < 0)
                            .OrderByDescending(f => f.IndexOf("altform-unplated", StringComparison.OrdinalIgnoreCase) >= 0).ThenBy(f => Math.Abs(Size(f) - 64)).FirstOrDefault();
                        if (logo == null) return null;
                        Directory.CreateDirectory(art);
                        File.Copy(logo, Path.Combine(art, "logo-xbox.png"), true);
                        return "logo-xbox.png";
                    }
                }
            }
            catch (Exception ex) { return Kept(art, "logo-xbox.png", ex); }
        }

        private static string Kept(string art, string name, Exception ex)
        {
            if (File.Exists(Path.Combine(art, name))) return name;
            Log.Write(name + ": " + ex.Message);
            return null;
        }

        private static int Size(string file) { using (var i = Image.FromFile(file)) return i.Width; }
    }
}
