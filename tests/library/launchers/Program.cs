// Runs the widget's own reading of Epic, GOG, Amazon Games and Heroic against made-up launcher files in a folder of its own:
// dotnet run --project tests/library/launchers
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

using SteamGridDB.Xbox.Services.LibraryManager;
using SteamGridDB.Xbox.Services.Xbox;

namespace SteamGridDB.Xbox.Services.Xbox
{
    // The widget's has more around it; the fields are the same
    public class CustomGameEntry
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string InstallLocation { get; set; }
        public string ExecutableName { get; set; }
        public string ExecutableCommandArgs { get; set; }
        public string ImagePath { get; set; }
    }
}

namespace SteamGridDB.Xbox.Services.Stores
{
    public static class StoreArtworkClient
    {
        public static string NormaliseTitle(string title) => new string((title ?? "").ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c == ' ').ToArray()).Trim();
        public static int TitleMatchScore(string one, string other) => NormaliseTitle(one) == NormaliseTitle(other) ? 100 : 0;
    }
}

internal static class Program
{
    private static int failed;

    [DllImport("winsqlite3.dll", CharSet = CharSet.Unicode)] private static extern int sqlite3_open16(string file, out IntPtr db);
    [DllImport("winsqlite3.dll", CharSet = CharSet.Ansi)] private static extern int sqlite3_exec(IntPtr db, string sql, IntPtr callback, IntPtr argument, IntPtr error);
    [DllImport("winsqlite3.dll")] private static extern int sqlite3_close(IntPtr db);

    private static void Check(string what, bool good)
    {
        Console.WriteLine((good ? "ok    " : "FAIL  ") + what);
        failed += good ? 0 : 1;
    }

    private static void Put(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text);
    }

    private static string Json(string path) => path.Replace("\\", "\\\\");

    private static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "xlm-launchers-" + Guid.NewGuid().ToString("N")), user = root + "\\user", work = root + "\\work", games = root + "\\games\\";
        Directory.CreateDirectory(work);

        foreach (string name in new[] { "Epic One", "Gog One", "Gog Two", "Nile One", "Amazon One", "Shared" })
        {
            Put(games + name + "\\game.exe", "MZ");
        }

        IntPtr db = IntPtr.Zero;

        try
        {
            string heroic = user + @"\AppData\Roaming\heroic\";
            Put(heroic + @"legendaryConfig\legendary\installed.json", $@"{{
                ""Quail"": {{ ""app_name"": ""Quail"", ""title"": ""Epic One™"", ""install_path"": ""{Json(games)}Epic One"", ""is_dlc"": false }},
                ""Dlc"": {{ ""app_name"": ""Dlc"", ""title"": ""Epic One extra"", ""install_path"": ""{Json(games)}Epic One"", ""is_dlc"": true }},
                ""Gone"": {{ ""app_name"": ""Gone"", ""title"": ""Deleted by hand"", ""install_path"": ""{Json(games)}Nowhere"", ""is_dlc"": false }},
                ""Bad"": {{ ""app_name"": ""x\"" & calc"", ""title"": ""Bad id"", ""install_path"": ""{Json(games)}Shared"", ""is_dlc"": false }} }}");
            Put(heroic + @"legendaryConfig\legendary\metadata\Quail.json", @"{ ""metadata"": { ""namespace"": ""space"", ""id"": ""item"" } }");
            Put(heroic + @"gog_store\installed.json", $@"{{ ""installed"": [
                {{ ""appName"": ""111"", ""install_path"": ""{games.Replace('\\', '/')}Gog One"", ""is_dlc"": false, ""platform"": ""windows"" }},
                {{ ""appName"": ""redist"", ""install_path"": """" }} ] }}");
            Put(games + @"Gog One\goggame-111.info", @"{ ""gameId"": ""111"", ""rootGameId"": ""111"", ""name"": ""Gog: One"" }");
            Put(games + @"Gog Two\goggame-222.info", @"{ ""gameId"": ""222"", ""rootGameId"": ""222"", ""name"": ""Gog Two!"", ""playTasks"": [ { ""isPrimary"": true, ""path"": ""game.exe"", ""arguments"": ""-x"" } ] }");
            Put(heroic + @"nile_config\nile\installed.json", $@"[ {{ ""id"": ""amzn1.adg.product.aaa"", ""version"": ""1"", ""path"": ""{Json(games)}Nile One"" }},
                {{ ""id"": ""amzn1.adg.product.same"", ""version"": ""1"", ""path"": ""{Json(games)}Shared"" }} ]");
            Put(heroic + @"nile_config\nile\library.json", @"[ { ""id"": ""other"", ""product"": { ""id"": ""amzn1.adg.product.aaa"", ""title"": ""Nile: One"" } } ]");

            string database = user + @"\AppData\Local\Amazon Games\Data\Games\Sql\GameInstallInfo.sqlite";
            Directory.CreateDirectory(Path.GetDirectoryName(database));
            sqlite3_open16(database, out db);
            // Left open and in the second file, as with Amazon Games running
            sqlite3_exec(db, "PRAGMA journal_mode=WAL; CREATE TABLE DbSet (Id TEXT, InstallDirectory TEXT, Installed INTEGER, ProductTitle TEXT, ProductAsin TEXT);" +
                $"INSERT INTO DbSet VALUES ('amzn1.adg.product.bbb', '{games}Amazon One', 1, 'Amazon One', NULL);" +
                $"INSERT INTO DbSet VALUES ('amzn1.adg.product.same', '{games}Shared', 1, 'Shared', NULL);" +
                $"INSERT INTO DbSet VALUES ('amzn1.adg.product.ccc', '{games}Gog One', 0, 'Not installed', NULL);" +
                "INSERT INTO DbSet VALUES ('amzn1.adg.product.ddd', NULL, 1, NULL, NULL);", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            Check("Amazon's newest changes are in the second file", new FileInfo(database + "-wal").Length > 0);

            List<ScannedGame> found = ExtraLaunchers.Read(user, work).Where(g => g.InstallFolder.StartsWith(root, StringComparison.OrdinalIgnoreCase)).ToList();
            ScannedGame Get(string key) => found.FirstOrDefault(g => g.Key == key);

            foreach (ScannedGame game in found)
            {
                Console.WriteLine($"      {game.Key} | {game.RawName} | {game.LauncherArguments} | {string.Join(",", game.StoreIds)}");
            }

            Check("five games, each once", found.Count == 5);
            Check("Heroic, Epic game", Get("heroic:legendary:Quail") is ScannedGame epic && epic.RawName == "Epic One" && epic.LauncherArguments == "\"heroic://launch/legendary/Quail\"" && epic.StoreIds.Single() == "epic:space:item");
            Check("Heroic, GOG game has its real name", Get("heroic:gog:111")?.RawName == "Gog: One");
            Check("Heroic, Amazon game has its real name", Get("heroic:nile:amzn1.adg.product.aaa")?.RawName == "Nile: One");
            Check("Amazon Games", Get("amazon:amzn1.adg.product.bbb")?.LauncherArguments == "\"amazon-games://play/amzn1.adg.product.bbb\"");
            Check("a game two launchers have is there once", found.Count(g => g.InstallFolder.EndsWith("Shared")) == 1 && Get("amazon:amzn1.adg.product.same") != null);

            ScannedGame gog = ExtraLaunchers.GogGame("222", games + "Gog Two\\");
            Check("GOG game starts with its own program", gog != null && gog.LauncherPath == null && gog.RawName == "Gog Two!" && gog.Executables.Single().Path == games + "Gog Two\\game.exe" && gog.Executables[0].Arguments == "-x");
            Check("not a GOG game without its file", ExtraLaunchers.GogGame("333", games + "Nile One") == null && ExtraLaunchers.GogGame("333", null) == null);

            ScannedGame store = LauncherLibraries.ParseEpicManifest(@"{ ""CatalogNamespace"": ""ns"", ""CatalogItemId"": ""it"", ""AppName"": ""App"", ""MainGameAppName"": ""App"", ""DisplayName"": ""Store game"", ""AppCategories"": [ ""games"" ], ""InstallLocation"": ""C:\\x"" }");
            Check("Epic's own record", store?.LauncherArguments == "\"com.epicgames.launcher://apps/ns%3Ait%3AApp?action=launch&silent=true\"");

            var battleNet = LauncherLibraries.ParseBattleNetList(@"{ ""installed"": [ { ""product_id"": ""wow_forever"", ""name"": ""World of Warcraft"", ""icon_path"": ""C:\\Games\\World of Warcraft\\World of Warcraft Launcher.exe"", ""launch_uri"": ""battlenet://game/wowf"" } ] }");
            Check("Battle.net's list keeps the launch link", battleNet.Count == 1 && battleNet[0].Uid == "wow_forever" && battleNet[0].Program == @"C:\Games\World of Warcraft\World of Warcraft Launcher.exe" && battleNet[0].LaunchUri == "battlenet://game/wowf");
            Check("WoW: Forever has its name", LauncherLibraries.BattleNetNames.TryGetValue("wow_forever", out string foreverName) && foreverName == "World of Warcraft: Forever");

            // As they end up in the Xbox app
            var entries = new Dictionary<string, CustomGameEntry>();

            foreach (ScannedGame game in found.Concat(new[] { gog }))
            {
                var entry = new CustomGameEntry { Title = game.RawName };
                ExeCandidate program = game.LauncherPath == null ? game.Executables.First() : null;
                LaunchTarget.Apply(entry, program?.Path ?? game.LauncherPath, program != null ? program.Arguments : game.LauncherArguments);
                entries[game.Key] = entry;
            }

            List<ScannedGame> all = found.Concat(new[] { gog }).ToList();
            Check("an added game is known again, and only that one", all.All(g => all.Where(o => ExtraLaunchers.Starts(entries[g.Key], o)).Single() == g));
            Check("links are opened by Windows", entries["heroic:legendary:Quail"].InstallLocation + entries["heroic:legendary:Quail"].ExecutableName == @"C:\Windows\explorer.exe");
            Check("nothing is missing", AddedGameChecker.Check(entries.Values, null, all).All(g => g.Problem == null));

            List<ScannedGame> fewer = all.Where(g => g.Key != "amazon:amzn1.adg.product.bbb").ToList();
            Check("an uninstalled game is noticed", AddedGameChecker.Check(entries.Values, null, fewer).Single(g => g.Problem != null).Problem == "no longer installed in Amazon Games");
            Check("a list that could not be read makes nothing missing", AddedGameChecker.Check(entries.Values, null, new List<ScannedGame>()).All(g => g.Problem == null));

            Put(heroic + @"legendaryConfig\legendary\installed.json", "{ broken");
            Put(heroic + @"gog_store\installed.json", "[]");
            Check("one broken list does not hide the others", ExtraLaunchers.Read(user, work).Count(g => g.InstallFolder.StartsWith(root, StringComparison.OrdinalIgnoreCase)) == 3);
        }
        finally
        {
            sqlite3_close(db);

            try { Directory.Delete(root, true); } catch (IOException) { }
        }

        Console.WriteLine(failed == 0 ? "all good" : failed + " failed");

        return failed;
    }
}
