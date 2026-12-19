using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace LibraryManager
{
    /// <summary>
    /// The apps in the Start menu with their icons, for the widget's "Add apps". Windows lists desktop programs and Store
    /// apps together there; the sandboxed widget cannot read that list itself.
    /// </summary>
    public static class InstalledApps
    {
        // Comes with a program but is not it, or is there already
        private static readonly Regex NotAnApp = new Regex(
            @"\b(un-?install\w*|deinstall\w*|read ?me|manual|documentation|docs|help|license|release notes|changelog|website|web ?site|homepage|faqs?|samples?|setup|installer|updater|recovery|bug report|error reporter)\b|^xbox$|^xbox library manager$",
            RegexOptions.IgnoreCase);

        private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        private static readonly string[] WantedTools = { "taskmgr.exe", "osk.exe", "mstsc.exe" };

        /// <summary>Writes apps.json and one picture for each app into the folder.</summary>
        public static int Write(string folder)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            var apps = new List<Dictionary<string, string>>();

            foreach (var app in Read())
            {
                var icon = Path.Combine(folder, apps.Count + ".png");
                if (!SaveIcon("shell:AppsFolder\\" + app["id"], icon)) continue;   // a shortcut to something that is gone
                app["icon"] = Path.GetFileName(icon);
                apps.Add(app);
            }

            File.WriteAllText(Path.Combine(folder, "apps.json"), new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(apps));
            return apps.Count;
        }

        private static IEnumerable<Dictionary<string, string>> Read()
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            var found = new List<Dictionary<string, string>>();

            foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items())
            {
                try
                {
                    string name = item.Name, id = item.Path;
                    var target = item.ExtendedProperty("System.Link.TargetParsingPath") as string ?? "";
                    var arguments = item.ExtendedProperty("System.Link.Arguments") as string ?? "";
                    bool store = id.IndexOf('!') > 0 && id.IndexOf('\\') < 0;

                    if (string.IsNullOrWhiteSpace(name) || NotAnApp.IsMatch(name)) continue;
                    // A Store app, or a shortcut to a program that is there. Anything else is a document or a web page
                    if (!store && !(target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(target))) continue;
                    // Games belong in the other list, and the Xbox app has its own games already
                    if (arguments.IndexOf("://", StringComparison.Ordinal) >= 0 || target.IndexOf(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                    // Windows' maintenance tools and command prompts would be half the list
                    if (target.StartsWith(Windows, StringComparison.OrdinalIgnoreCase) && !WantedTools.Contains(Path.GetFileName(target), StringComparer.OrdinalIgnoreCase)) continue;

                    found.Add(new Dictionary<string, string> { { "name", name }, { "id", id }, { "program", store ? "" : target }, { "arguments", store ? "" : arguments } });
                }
                catch (Exception ex) when (ex is COMException || ex is ArgumentException || ex is InvalidCastException) { }
            }

            // The same program can be in there twice, from two shortcuts
            return found.GroupBy(a => a["name"], StringComparer.CurrentCultureIgnoreCase).Select(g => g.First()).OrderBy(a => a["name"], StringComparer.CurrentCultureIgnoreCase);
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(Size size, int flags, out IntPtr bitmap);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfo
        {
            public int Type, Width, Height, WidthBytes;
            public short Planes, BitsPixel;
            public IntPtr Bits;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr context, [MarshalAs(UnmanagedType.LPStruct)] Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
        [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr handle, int size, out BitmapInfo info);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);

        private static bool SaveIcon(string item, string file)
        {
            const int iconOnly = 4;
            IShellItemImageFactory factory;
            if (SHCreateItemFromParsingName(item, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out factory) != 0) return false;

            IntPtr handle = IntPtr.Zero;
            try
            {
                if (factory.GetImage(new Size(256, 256), iconOnly, out handle) != 0) return false;

                BitmapInfo info;
                if (GetObject(handle, Marshal.SizeOf(typeof(BitmapInfo)), out info) == 0 || info.BitsPixel != 32 || info.Bits == IntPtr.Zero) return false;

                // Image.FromHbitmap forgets what is see-through. The rows are stored from the bottom up
                using (var picture = new Bitmap(info.Width, info.Height, info.WidthBytes, PixelFormat.Format32bppPArgb, info.Bits))
                using (var copy = new Bitmap(picture))
                {
                    copy.RotateFlip(RotateFlipType.RotateNoneFlipY);
                    copy.Save(file, ImageFormat.Png);
                }

                return true;
            }
            catch (Exception ex) when (ex is ExternalException || ex is ArgumentException || ex is IOException) { return false; }
            finally
            {
                if (handle != IntPtr.Zero) DeleteObject(handle);
                Marshal.ReleaseComObject(factory);
            }
        }
    }
}
