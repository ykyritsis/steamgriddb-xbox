using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

using SteamGridDB.Xbox.Services.Stores;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    /// <summary>
    /// Turns folder and program names into game titles: removes version numbers and tags, splits joined words,
    /// expands common abbreviations, and scores how well a store's title fits.
    /// </summary>
    public static class TitleMatcher
    {
        /// <summary>Scores at or above this are used without asking the user.</summary>
        public const double SureScore = 0.9;

        private static readonly Regex bracketed = new Regex(@"[\(\[\{][^\)\]\}]*[\)\]\}]");
        private static readonly Regex releaseSuffix = new Regex(@"-[A-Za-z0-9]+$");
        private static readonly Regex version = new Regex(@"(?<![A-Za-z0-9])(v\.?\s?\d+([._]\d+)*[a-z]?|build[ ._-]?\d+|\d+([._]\d+){2,}[a-z]?|\d{6,})(?![A-Za-z0-9])", RegexOptions.IgnoreCase);
        private static readonly Regex tags = new Regex(@"(?<![A-Za-z0-9])(repack|portable|multi\d*|gog|drm[ -]?free|windows|win(32|64)|x(64|86)|pc|setup|installer|early access|incl\w* dlcs?|all dlcs?)(?![A-Za-z0-9])", RegexOptions.IgnoreCase);
        private static readonly Regex joinedWords = new Regex(@"(?<=[a-z])(?=[A-Z0-9])|(?<=[A-Z])(?=[A-Z][a-z])|(?<=[0-9])(?=[A-Z][a-z])");
        private static readonly Regex edition = new Regex(@"[\s:,-]*\b(game of the year|goty|deluxe|digital deluxe|ultimate|definitive|complete|gold|enhanced|special|legendary|anniversary|collector'?s|premium|standard|royal|director'?s cut)(\s+edition)?\s*$|[\s:,-]*\bedition\s*$", RegexOptions.IgnoreCase);
        private static readonly Regex numberedSeries = new Regex(@"^([a-z]{2,5}?)(\d{1,2}|ii|iii|iv|v|vi|vii|viii|ix|x|xi|xii|xiii|xiv|xv|xvi)$");

        // Names that say nothing about the game
        private static readonly HashSet<string> genericNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "game", "games", "bin", "binaries", "launcher", "launch", "start", "startgame", "run", "main", "app", "application", "client", "play",
            "win64", "win32", "x64", "x86", "shipping", "release", "default", "new folder", "project", "product name", "my project",
            "bootstrappackagedgame", "bootstrap packaged game", "unreal engine", "unrealengine", "ue4game", "ue4 game", "unity", "unity player",
            "electron", "nw", "nwjs", "nw js", "godot", "godot engine", "rpg maker", "rpg rt", "renpy", "ren py", "java", "javaw", "love", "dosbox",
            "scummvm", "gamemaker"
        };

        // Whole names, after NormaliseTitle and with spaces removed
        private static readonly Dictionary<string, string> knownNames = new Dictionary<string, string>
        {
            { "gta3", "Grand Theft Auto III" }, { "gtaiii", "Grand Theft Auto III" },
            { "gtavc", "Grand Theft Auto: Vice City" }, { "gtasa", "Grand Theft Auto: San Andreas" },
            { "gta4", "Grand Theft Auto IV" }, { "gtaiv", "Grand Theft Auto IV" },
            { "gta5", "Grand Theft Auto V" }, { "gtav", "Grand Theft Auto V" },
            { "rdr", "Red Dead Redemption" }, { "rdr2", "Red Dead Redemption 2" },
            { "tw3", "The Witcher 3: Wild Hunt" }, { "witcher3", "The Witcher 3: Wild Hunt" },
            { "falloutnv", "Fallout: New Vegas" }, { "fnv", "Fallout: New Vegas" }, { "fonv", "Fallout: New Vegas" },
            { "fo3", "Fallout 3" }, { "fo4", "Fallout 4" }, { "fo76", "Fallout 76" },
            { "tesv", "The Elder Scrolls V: Skyrim" }, { "skyrim", "The Elder Scrolls V: Skyrim" },
            { "skyrimse", "The Elder Scrolls V: Skyrim Special Edition" },
            { "oblivion", "The Elder Scrolls IV: Oblivion" }, { "morrowind", "The Elder Scrolls III: Morrowind" },
            { "hl", "Half-Life" }, { "hl2", "Half-Life 2" }, { "bg3", "Baldur's Gate 3" }, { "cp2077", "Cyberpunk 2077" },
            { "kcd", "Kingdom Come: Deliverance" }, { "kcd2", "Kingdom Come: Deliverance II" },
            { "mgsv", "Metal Gear Solid V: The Phantom Pain" }, { "mgsvtpp", "Metal Gear Solid V: The Phantom Pain" },
            { "dxhr", "Deus Ex: Human Revolution" }, { "dxmd", "Deus Ex: Mankind Divided" },
            { "botw", "The Legend of Zelda: Breath of the Wild" }, { "totk", "The Legend of Zelda: Tears of the Kingdom" },
            { "sm64", "Super Mario 64" }, { "hzd", "Horizon Zero Dawn" }, { "dos2", "Divinity: Original Sin 2" },
            { "sekiro", "Sekiro: Shadows Die Twice" },
            { "codbo4", "Call of Duty: Black Ops 4" }, { "bo4", "Call of Duty: Black Ops 4" },
            { "bo3", "Call of Duty: Black Ops III" }, { "bo2", "Call of Duty: Black Ops II" }
        };

        // Series abbreviations, usable inside a longer name ("CoD Black Ops", "NFS Heat"). Those with two letters are
        // too ambiguous alone and only count with a number attached ("RE4", "FF7").
        private static readonly Dictionary<string, string> seriesNames = new Dictionary<string, string>
        {
            { "gta", "grand theft auto" }, { "cod", "call of duty" }, { "nfs", "need for speed" }, { "mgs", "metal gear solid" },
            { "dmc", "devil may cry" }, { "lbp", "littlebigplanet" }, { "tes", "the elder scrolls" }, { "thps", "tony hawk s pro skater" },
            { "ff", "final fantasy" }, { "re", "resident evil" }, { "kh", "kingdom hearts" }, { "rdr", "red dead redemption" },
            { "nms", "no man s sky" }, { "kotor", "star wars knights of the old republic" }, { "swbf", "star wars battlefront" }
        };

        private static readonly Dictionary<string, string> romanNumerals = new Dictionary<string, string>
        {
            { "ii", "2" }, { "iii", "3" }, { "iv", "4" }, { "v", "5" }, { "vi", "6" }, { "vii", "7" }, { "viii", "8" }, { "ix", "9" },
            { "xi", "11" }, { "xii", "12" }, { "xiii", "13" }, { "xiv", "14" }, { "xv", "15" }, { "xvi", "16" }
        };

        /// <summary>
        /// "Hollow.Knight.v1.5.78-GROUP" -> "Hollow Knight", "Cyberpunk2077" -> "Cyberpunk 2077".
        /// </summary>
        public static string CleanName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return string.Empty;
            }

            string text = bracketed.Replace(name, " ");

            // Dots or underscores instead of spaces: a trailing "-word" is then a release tag, not part of the title
            if (!text.Trim().Contains(" ") && (text.Count(c => c == '.') >= 2 || text.Contains("_")))
            {
                text = releaseSuffix.Replace(text, string.Empty);
            }

            bool dotted = !text.Trim().Contains(" ");
            text = version.Replace(text, " ").Replace('_', ' ');

            if (dotted)
            {
                text = text.Replace('.', ' ');
            }

            text = tags.Replace(text, " ");
            text = Regex.Replace(text, @"\s+", " ").Trim(' ', '-', '.', ',', '+', '_');

            if (!text.Contains(" "))
            {
                text = joinedWords.Replace(text, " ");
            }

            return text;
        }

        public static bool IsGeneric(string name)
        {
            string trimmed = (name ?? string.Empty).Trim();

            return trimmed.Length < 2 || genericNames.Contains(trimmed) || genericNames.Contains(StoreArtworkClient.NormaliseTitle(trimmed));
        }

        /// <summary>
        /// The full title for a known abbreviation ("GTAV", "FalloutNV"), or null.
        /// </summary>
        public static string ExpandKnownName(string name)
        {
            string key = StoreArtworkClient.NormaliseTitle(name).Replace(" ", string.Empty);

            return knownNames.TryGetValue(key, out string title) ? title : null;
        }

        /// <summary>
        /// Names to look a game up by, best first. Empty when the name says nothing about the game.
        /// </summary>
        public static List<string> GetSearchNames(string name)
        {
            string clean = CleanName(name);
            var names = new List<string>();

            if (IsGeneric(clean))
            {
                return names;
            }

            AddDistinct(names, ExpandKnownName(clean));

            string[] words = StoreArtworkClient.NormaliseTitle(clean).Split(' ');
            string expanded = string.Join(" ", words.Select(ExpandSeries));

            if (expanded != string.Join(" ", words))
            {
                AddDistinct(names, expanded);
            }

            AddDistinct(names, clean);

            string withoutEdition = edition.Replace(clean, string.Empty).Trim();

            if (withoutEdition.Length > 2)
            {
                AddDistinct(names, withoutEdition);
            }

            return names;
        }

        /// <summary>
        /// How well a store title fits a search name: 1 for the same title, at least SureScore when it only adds a
        /// subtitle, and never above 0.6 when the sequel numbers differ.
        /// </summary>
        public static double Score(string searched, string candidate)
        {
            string[] a = GetWords(searched);
            string[] b = GetWords(candidate);

            if (a.Length == 0 || b.Length == 0)
            {
                return 0;
            }

            if (a.SequenceEqual(b))
            {
                return 1.0;
            }

            if (string.Concat(a) == string.Concat(b))
            {
                return 0.98;
            }

            bool sameNumbers = new HashSet<string>(a.Where(IsNumber)).SetEquals(b.Where(IsNumber));

            // "The Witcher 3" -> "The Witcher 3: Wild Hunt". Only for names of two words or more: "Portal" must not
            // become "Portal: Prelude"
            if (sameNumbers && a.Length >= 2 && b.Length > a.Length && HasSubtitleAfter(candidate, a))
            {
                return b.Length - a.Length <= 4 ? 0.92 : 0.8;
            }

            // Initials are a good hint, never proof
            if (a.Length == 1 && a[0].Length >= 3 && a[0].Length <= 6 && a[0] == Initials(b))
            {
                return 0.8;
            }

            double common = a.Intersect(b).Count();
            double score = 0.85 * common / Math.Max(a.Distinct().Count(), b.Distinct().Count());

            return sameNumbers ? score : Math.Min(0.6, score);
        }

        /// <summary>
        /// First letters of each word, with numbers kept whole: "Black Ops 4" -> "bo4".
        /// </summary>
        public static string Initials(string name) => Initials(StoreArtworkClient.NormaliseTitle(name).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));

        private static string Initials(string[] words) => string.Concat(words.Select(w => IsNumber(w) ? w : w.Substring(0, 1)));

        private static bool HasSubtitleAfter(string candidate, string[] start)
        {
            int separator = candidate.IndexOfAny(new[] { ':', '–', '—' });

            if (separator < 0)
            {
                separator = candidate.IndexOf(" - ", StringComparison.Ordinal);
            }

            return separator > 0 && GetWords(candidate.Substring(0, separator)).SequenceEqual(start);
        }

        /// <summary>
        /// Comparable words of a title: no leading article, numerals as digits, series abbreviations written out.
        /// </summary>
        private static string[] GetWords(string title)
        {
            string[] raw = StoreArtworkClient.NormaliseTitle(title).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> words = string.Join(" ", raw.Select(ExpandSeries))
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => romanNumerals.TryGetValue(w, out string digits) ? digits : w)
                .ToList();

            if (words.Count > 1 && words[0] == "the")
            {
                words.RemoveAt(0);
            }

            return words.ToArray();
        }

        private static string ExpandSeries(string word, int index)
        {
            if (word.Length > 2 && seriesNames.TryGetValue(word, out string series))
            {
                return series;
            }

            Match numbered = index == 0 ? numberedSeries.Match(word) : Match.Empty;

            return numbered.Success && seriesNames.TryGetValue(numbered.Groups[1].Value, out series) ? $"{series} {numbered.Groups[2].Value}" : word;
        }

        private static bool IsNumber(string word) => word.All(char.IsDigit);

        private static void AddDistinct(List<string> names, string name)
        {
            if (!string.IsNullOrWhiteSpace(name) && !names.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
            {
                names.Add(name);
            }
        }
    }
}
