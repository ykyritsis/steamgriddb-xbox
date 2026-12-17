// Stand-in for Moonlight and for a Sunshine PC, for tests only.
using System; using System.IO; using System.Linq; using System.Net; using System.Runtime.InteropServices; using System.Text; using System.Threading;
static class P {
  delegate IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l);
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WC { public uint style; public Proc proc; public int a, b; public IntPtr inst, icon, cur, bg; public string menu, name; }
  [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref WC c);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string c, string t, uint s, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr d);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr DefWindowProc(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern int GetMessage(out Msg m, IntPtr h, uint a, uint b);
  [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref Msg m);
  [DllImport("user32.dll")] static extern void PostQuitMessage(int c);
  static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;
  static void Log(string s) { for (int i = 0; i < 20; i++) try { File.AppendAllText(Path.Combine(Dir, "calls.txt"), DateTime.Now.ToString("HH:mm:ss ") + s + "\r\n"); return; } catch (IOException) { Thread.Sleep(20); } }
  static string Current { get { var f = Path.Combine(Dir, "current.txt"); return File.Exists(f) ? File.ReadAllText(f) : "0"; } set { File.WriteAllText(Path.Combine(Dir, "current.txt"), value); } }
  static string mine; static void MoonLog(string s) { if (mine == null) mine = Path.Combine(Path.GetTempPath(), "Moonlight-" + DateTime.UtcNow.Ticks + ".log"); File.AppendAllText(mine, "00:00:01 - " + s + "\n"); }
  static Proc keep;
  [STAThread] static int Main(string[] a) {
    if (a.Length == 0) return 1;
    if (a[0] == "server") return Server();
    Log(string.Join(" | ", a));
    var games = File.ReadAllLines(Path.Combine(Dir, "games.txt"));   // id;name
    if (a[0] == "list") {
      Thread.Sleep(File.Exists(Path.Combine(Dir, "hanglist")) ? 600000 : 1500);
      var o = new StreamWriter(Console.OpenStandardOutput(), Encoding.Default);
      o.Write("Name, ID, HDR Support, App Collection Game, Hidden, Direct Launch, Boxart URL\n");
      foreach (var g in games) { var f = g.Split(';'); o.Write("\"" + f[1] + "\"," + f[0] + ",true,false,false,false,\"" + new Uri(Path.Combine(Dir, "art", f[0] + ".png")).AbsoluteUri + "\"\n"); }
      o.Flush(); return 0;
    }
    if (a[0] == "quit" && File.Exists(Path.Combine(Dir, "asleep"))) { Thread.Sleep(3000); return 1; }
    if (a[0] == "quit") { Thread.Sleep(1200); Current = "0"; MoonLog("Quit response: <cancel>1</cancel>"); return 0; }
    if (a[0] == "stream") {
      var id = games.Select(g => g.Split(';')).Where(f => f[1] == a[2]).Select(f => f[0]).FirstOrDefault();
      if (id == null) return 3;
      Thread.Sleep(File.Exists(Path.Combine(Dir, "slow")) ? 6000 : 1500); MoonLog("Launch response: " + (Current == id ? "<resume>1</resume>" : "<gamesession>1</gamesession>")); Current = id;
      if (File.Exists(Path.Combine(Dir, "blocked"))) { Thread.Sleep(2000); MoonLog("Failed to establish ENet connection on UDP port 47999: unexpected event 2 (error: 0)"); return 0; }
      keep = (h, m, w, l) => { if (m == 0x10 && File.Exists(Path.Combine(Dir, "hang"))) return IntPtr.Zero; if (m == 2) PostQuitMessage(0); return DefWindowProc(h, m, w, l); };
      var c = new WC { proc = keep, name = "SDL_app", inst = Marshal.GetHINSTANCE(typeof(P).Module) };
      RegisterClass(ref c);
      CreateWindowEx(0x08000000, "SDL_app", "TestPC - Moonlight", 0x10CF0000, 20, 20, 260, 120, IntPtr.Zero, IntPtr.Zero, c.inst, IntPtr.Zero);
      Msg g2; while (GetMessage(out g2, IntPtr.Zero, 0, 0) > 0) DispatchMessage(ref g2);
      return 0;
    }
    return 1;
  }
  static int Server() {
    var l = new HttpListener(); l.Prefixes.Add("http://127.0.0.1:48999/"); l.Start();
    while (true) {
      var c = l.GetContext();
      if (File.Exists(Path.Combine(Dir, "asleep"))) { c.Response.Abort(); continue; }
      var x = Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><root status_code=\"200\"><hostname>TestPC</hostname><uniqueid>AAAA1111-0000-4000-8000-000000000002</uniqueid><FrameLimiterSupported>1</FrameLimiterSupported><currentgame>0</currentgame><state>SUNSHINE_SERVER_FREE</state></root>");
      c.Response.OutputStream.Write(x, 0, x.Length); c.Response.Close();
    }
  }
}
