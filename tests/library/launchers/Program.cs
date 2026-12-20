// Runs the widget's own reading of Epic, GOG, Amazon Games, Heroic and Irori against made-up launcher files in a folder of its own:
// dotnet run --project tests/library/launchers
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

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

    private static byte[] Text(string text) => System.Text.Encoding.UTF8.GetBytes(text);

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    // A protobuf field that holds bytes; lengths stay under 16384 here
    private static byte[] Field(int number, byte[] value) => Concat(new[] { (byte)(number << 3 | 2) },
        value.Length < 128 ? new[] { (byte)value.Length } : new[] { (byte)(value.Length & 0x7F | 0x80), (byte)(value.Length >> 7) }, value);

    private static string Json(string path) => path.Replace("\\", "\\\\");

    // The manifest Epic's launcher keeps in .egstore: a header, then a zlib compressed body whose first section names the app
    private static void PutEpicManifest(string path, string appName)
    {
        byte[] meta;

        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write((byte)0); // data version
                writer.Write(0u);      // feature level
                writer.Write((byte)0); // is file data
                writer.Write(0u);      // app id
                WriteEpicString(writer, appName);
                WriteEpicString(writer, "1.0"); // build version
                WriteEpicString(writer, string.Empty); // launch executable
                WriteEpicString(writer, string.Empty); // launch command
                writer.Write(0u); // prerequisite ids
                WriteEpicString(writer, string.Empty); // prerequisite name
                WriteEpicString(writer, string.Empty); // prerequisite path
                WriteEpicString(writer, string.Empty); // prerequisite arguments
            }

            meta = stream.ToArray();
        }

        byte[] body;

        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write((uint)(4 + meta.Length));
                writer.Write(meta);
            }

            body = stream.ToArray();
        }

        byte[] compressed;

        using (var stream = new MemoryStream())
        {
            using (var zlib = new ZLibStream(stream, CompressionLevel.Optimal, true))
            {
                zlib.Write(body, 0, body.Length);
            }

            compressed = stream.ToArray();
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path));

        using (var file = File.Create(path))
        using (var writer = new BinaryWriter(file))
        {
            writer.Write(0x44BEC00Cu);
            writer.Write(41u); // header size
            writer.Write((uint)body.Length);
            writer.Write((uint)compressed.Length);
            writer.Write(new byte[20]); // SHA-1
            writer.Write((byte)1); // zlib compressed
            writer.Write(17u); // manifest version
            writer.Write(compressed);
        }
    }

    private static void WriteEpicString(BinaryWriter writer, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);

        writer.Write(bytes.Length + 1);
        writer.Write(bytes);
        writer.Write((byte)0);
    }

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

            // Epic's new launcher: installations.jsonl, the catalog cache and the installed build's manifest
            string egl2 = user + @"\AppData\Local\com.epicgames.eglv2";
            string v2Game = games + "Epic V2", v2Manifest = games + "Epic Manifest", v2Gone = games + "Epic Gone",
                v2Dlc = games + "Epic V2 Dlc", v2Tool = games + "Epic Tool", v2Half = games + "Epic Half";

            foreach (string folder in new[] { v2Game, v2Manifest, v2Gone, v2Dlc, v2Tool, v2Half })
            {
                Put(folder + "\\game.exe", "MZ");
            }

            string epicOne = "11111111111111111111111111111111", epicTwo = "22222222222222222222222222222222",
                epicThree = "33333333333333333333333333333333", epicDlc = "44444444444444444444444444444444",
                epicTool = "55555555555555555555555555555555", epicHalf = "66666666666666666666666666666666";

            Put(egl2 + @"\installations.jsonl", string.Join("\n", new[]
            {
                @"{ ""version"": 1, ""writtenAt"": ""2026-10-14T22:52:11Z"", ""entries"": 0 }",
                $@"{{ ""installationId"": ""{epicOne}"", ""complete"": false, ""dir"": ""{Json(v2Game)}"", ""namespace"": ""ns2"", ""itemId"": ""item2"", ""writtenAt"": ""2026-10-14T15:22:55Z"" }}",
                $@"{{ ""installationId"": ""{epicOne}"", ""complete"": true, ""dir"": ""{Json(v2Game)}"", ""namespace"": ""ns2"", ""itemId"": ""item2"", ""writtenAt"": ""2026-10-14T15:32:55Z"" }}",
                $@"{{ ""installationId"": ""{epicTwo}"", ""complete"": true, ""dir"": ""{Json(v2Manifest)}"", ""namespace"": ""ns2"", ""itemId"": ""item6"", ""writtenAt"": ""2026-10-14T15:42:55Z"" }}",
                $@"{{ ""installationId"": ""{epicThree}"", ""complete"": true, ""dir"": ""{Json(v2Gone)}"", ""namespace"": ""ns2"", ""itemId"": ""item4"", ""writtenAt"": ""2026-10-14T15:52:55Z"" }}",
                $@"{{ ""installationId"": ""{epicThree}"", ""deleted"": true, ""writtenAt"": ""2026-10-14T16:02:55Z"" }}",
                $@"{{ ""installationId"": ""{epicDlc}"", ""complete"": true, ""dir"": ""{Json(v2Dlc)}"", ""namespace"": ""ns2"", ""itemId"": ""item5"", ""parentInstallationId"": ""{epicOne}"", ""writtenAt"": ""2026-10-14T16:12:55Z"" }}",
                $@"{{ ""installationId"": ""{epicTool}"", ""complete"": true, ""dir"": ""{Json(v2Tool)}"", ""namespace"": ""ns2"", ""itemId"": ""item3"", ""writtenAt"": ""2026-10-14T16:22:55Z"" }}",
                $@"{{ ""installationId"": ""{epicHalf}"", ""complete"": false, ""dir"": ""{Json(v2Half)}"", ""namespace"": ""ns2"", ""itemId"": ""item7"", ""writtenAt"": ""2026-10-14T16:32:55Z"" }}"
            }));

            Put(egl2 + @"\cache\prod\catalog-cache.json", $@"{{ ""schemaVersion"": 1, ""locale"": ""en"", ""entries"": {{
                ""item2"": {{ ""item"": {{ ""id"": ""item2"", ""title"": ""Epic V2 Game"", ""namespace"": ""ns2"", ""categories"": [ {{ ""path"": ""games"" }} ], ""releaseInfo"": [ {{ ""appId"": ""V2App"", ""platform"": [ ""Windows"" ] }} ] }}, ""expiresAt"": 0 }},
                ""item3"": {{ ""item"": {{ ""id"": ""item3"", ""title"": ""Epic Tool"", ""namespace"": ""ns2"", ""categories"": [ {{ ""path"": ""plugins"" }} ], ""releaseInfo"": [ {{ ""appId"": ""ToolApp"", ""platform"": [ ""Windows"" ] }} ] }}, ""expiresAt"": 0 }} }} }}");

            PutEpicManifest(v2Game + $"\\.egstore\\{epicOne}.manifest", "ManifestApp");
            PutEpicManifest(v2Manifest + $"\\.egstore\\{epicTwo}.manifest", "OnlyManifest");

            // What the new launcher keeps of the old one's records after taking its installs over
            Put(egl2 + @"\import-scan\v1-items\archived.item", @"{ ""CatalogItemId"": ""item6"", ""AppName"": ""OldApp"", ""DisplayName"": ""Archived Title"" }");

            List<ScannedGame> v2 = LauncherLibraries.ReadEpic(user).Where(g => g.InstallFolder.StartsWith(root, StringComparison.OrdinalIgnoreCase)).ToList();
            Check("Epic's new launcher: catalog name and title", v2.Single(g => g.InstallFolder == v2Game) is ScannedGame v2One && v2One.RawName == "Epic V2 Game" && v2One.LauncherArguments == "\"com.epicgames.launcher://apps/ns2%3Aitem2%3AV2App?action=launch&silent=true\"" && v2One.StoreIds.Single() == "epic:ns2:item2");
            Check("Epic's new launcher: manifest name when the catalog has none", v2.Single(g => g.InstallFolder == v2Manifest).LauncherArguments.Contains("%3Aitem6%3AOnlyManifest"));
            Check("Epic's new launcher: the old launcher's title when the catalog has none", v2.Single(g => g.InstallFolder == v2Manifest).RawName == "Archived Title");
            Check("Epic's new launcher: deleted, unfinished, DLC and tools left out", v2.Count == 2);

            // Irori: its own install records, in Heroic's shapes
            string iroriHome = Environment.GetEnvironmentVariable("IRORI_HOME");
            Environment.SetEnvironmentVariable("IRORI_HOME", null);

            string irori = user + @"\AppData\Roaming\irori\stores\";
            string iroriEpic = games + "Irori Epic", iroriGog = games + "Irori Gog", iroriAmazon = games + "Irori Amazon", iroriItch = games + "Irori Itch";

            foreach (string folder in new[] { iroriEpic, iroriGog, iroriAmazon, iroriItch })
            {
                Put(folder + "\\game.exe", "MZ");
            }

            Put(irori + @"legendary\installs.json", $@"{{ ""IEpic"": {{ ""app_name"": ""IEpic"", ""title"": """", ""install_path"": ""{Json(iroriEpic)}"", ""is_dlc"": false }} }}");
            Put(irori + @"legendary\library.json", @"[ { ""app_name"": ""IEpic"", ""app_title"": ""Irori Epic Title"", ""metadata"": { ""namespace"": ""space2"", ""id"": ""item7"", ""title"": ""Irori Epic Game"" } } ]");
            Put(irori + @"gog\installed.json", $@"{{ ""installed"": [ {{ ""appName"": ""444"", ""install_path"": ""{Json(iroriGog)}"", ""is_dlc"": false }} ] }}");
            Put(iroriGog + "\\goggame-444.info", @"{ ""gameId"": ""444"", ""rootGameId"": ""444"", ""name"": ""Irori GOG Game"" }");
            Put(irori + @"nile\installed.json", $@"{{ ""amzn1.adg.product.irori"": {{ ""version"": ""1"", ""path"": ""{Json(iroriAmazon)}"" }} }}");
            Put(irori + @"nile\entitlements.json", @"[ { ""id"": ""ent"", ""product"": { ""id"": ""amzn1.adg.product.irori"", ""title"": ""Irori Amazon Game"" } } ]");
            Put(irori + @"itch\installed.json", $@"{{ ""555"": {{ ""title"": ""Irori Itch Game"", ""install_path"": ""{Json(iroriItch)}"" }} }}");

            List<ScannedGame> iroriFound = ExtraLaunchers.Read(user, work).Where(g => g.Key.StartsWith("irori:")).ToList();
            ScannedGame GetIrori(string key) => iroriFound.FirstOrDefault(g => g.Key == key);
            Check("Irori: four games from four stores", iroriFound.Count == 4);
            Check("Irori, Epic game", GetIrori("irori:legendary:IEpic") is ScannedGame iroriOne && iroriOne.RawName == "Irori Epic Game" && iroriOne.LauncherArguments == "\"irori://launch/legendary/IEpic\"" && iroriOne.StoreIds.Single() == "epic:space2:item7");
            Check("Irori, GOG game", GetIrori("irori:gog:444") is ScannedGame iroriGogGame && iroriGogGame.RawName == "Irori GOG Game" && iroriGogGame.StoreIds.Single() == "gog:444");
            Check("Irori, Amazon game", GetIrori("irori:nile:amzn1.adg.product.irori")?.RawName == "Irori Amazon Game");
            Check("Irori, itch.io game", GetIrori("irori:itch:555")?.RawName == "Irori Itch Game");

            var iroriEntries = new Dictionary<string, CustomGameEntry>();

            foreach (ScannedGame game in iroriFound)
            {
                var entry = new CustomGameEntry { Title = game.RawName };
                LaunchTarget.Apply(entry, game.LauncherPath, game.LauncherArguments);
                iroriEntries[game.Key] = entry;
            }

            Check("Irori games are known again", iroriFound.All(g => ExtraLaunchers.Starts(iroriEntries[g.Key], g)));
            Check("an uninstalled Irori game is noticed", ExtraLaunchers.LauncherWithout(iroriEntries["irori:gog:444"], iroriFound.Where(g => g.Key != "irori:gog:444").ToList()) == "Irori");
            Environment.SetEnvironmentVariable("IRORI_HOME", iroriHome);

            // Battle.net: its own record still lists games its list for the Xbox app leaves out
            string wow = games + "World of Warcraft", odd = games + "Odd";
            Put(wow + "\\World of Warcraft Launcher.exe", "MZ");
            Put(wow + "\\_forever_\\Wow.exe", "MZ");
            Put(odd + "\\readme.txt", "no launcher here");

            byte[] Install(string uid, string code, string folder) => Field(1, Concat(Field(1, Text(uid)), Field(2, Text(code)), new byte[] { 0x20, 0x96, 0x01 }, Field(3, Field(1, Text(folder.Replace('\\', '/'))))));
            byte[] productDb = Concat(Install("wowf", "wowf", wow), Install("agent", "agent", wow), Install("listed", "x", wow), Install("odd", "odd", odd),
                Install("Bad uid", "x", wow), new byte[] { 0x18, 0x01 });

            List<(string Uid, string Code, string Folder)> installs = LauncherLibraries.ParseBattleNetProductDb(productDb);
            Check("Battle.net's record is read", installs.Count == 4 && installs[0].Folder == wow);
            List<ScannedGame> bnet = ExtraLaunchers.BattleNetMissing(installs, new[] { "listed" }).ToList();
            Check("Battle.net: only the game the Xbox app can't see, started with its launcher", bnet.Count == 1 && bnet[0].Key == "bnet:wowf" &&
                bnet[0].RawName == "World of Warcraft: Forever" && bnet[0].Executables.Single().Path == wow + "\\World of Warcraft Launcher.exe");
            Check("Battle.net: a broken record reads as nothing", LauncherLibraries.ParseBattleNetProductDb(new byte[] { 0x0A, 0xFF, 0xFF, 0x01 }).Count == 0 &&
                LauncherLibraries.ParseBattleNetProductDb(new byte[] { 0x0A, 0x80 }).Count == 0);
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
