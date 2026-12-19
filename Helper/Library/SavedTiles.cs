using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace LibraryManager
{
    /// <summary>
    /// While it starts, the Xbox app shows the tiles it saved last time: the games it listed and the ones played last. A game
    /// that was taken out in between is still in there, so it comes back for up to half a minute, without its cover. This
    /// takes such games out of the saved tiles as well. Only for games and apps added by hand, and only while the Xbox app
    /// is closed. It writes both files again by itself.
    /// </summary>
    internal static class SavedTiles
    {
        private const string Added = "CustomLibraryManagement";

        private static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024, RecursionLimit = 200 };

        /// <summary>Never throws: the tiles would only be right a little later.</summary>
        public static void DropRemoved(string localState)
        {
            try
            {
                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var list in new[] { Path.Combine(localState, "ThirdPartyLibraries", Added, Added + ".manifest"), Path.Combine(localState, Added, Added + ".manifest") })
                {
                    if (!File.Exists(list)) continue;
                    // A list that cannot be read says nothing about what is gone
                    var games = (json.DeserializeObject(File.ReadAllText(list)) as Dictionary<string, object>)?["gameCache"] as Dictionary<string, object>;
                    if (games == null) return;
                    foreach (var game in games)
                    {
                        ids.Add(Plain(game.Key));
                        ids.Add(Plain((game.Value as Dictionary<string, object>)?.Where(v => v.Key == "id").Select(v => v.Value as string).FirstOrDefault()));
                    }
                }

                Change(Path.Combine(localState, "catalog", "third-party.json"), root =>
                {
                    object[] left;
                    if (!Left(root["items"], ids, out left)) return false;
                    root["items"] = left;
                    return true;
                });

                var played = Path.Combine(localState, "native-mru");
                foreach (var file in Directory.Exists(played) ? Directory.GetFiles(played, "*.json") : new string[0])
                    Change(file, root =>
                    {
                        object[] left;
                        if (!Left(json.DeserializeObject((string)root["data"]), ids, out left)) return false;
                        root["data"] = json.Serialize(left);
                        return true;
                    });
            }
            catch (Exception ex) when (Expected(ex)) { }
        }

        /// <summary>False when nothing has to go.</summary>
        private static bool Left(object items, HashSet<string> ids, out object[] left)
        {
            var all = ((IEnumerable)items).Cast<object>().ToArray();
            left = all.Where(i =>
            {
                var tile = i as Dictionary<string, object>;
                object provider, id;
                return tile == null || !tile.TryGetValue("providerId", out provider) || !Added.Equals(provider as string) ||
                    !tile.TryGetValue("storeId", out id) || !(id is string) || ids.Contains(Plain((string)id));
            }).ToArray();
            return left.Length < all.Length;
        }

        private static void Change(string file, Func<Dictionary<string, object>, bool> change)
        {
            try
            {
                if (!File.Exists(file)) return;
                var root = json.DeserializeObject(File.ReadAllText(file)) as Dictionary<string, object>;
                if (root == null || !change(root)) return;
                // The widget tells from the time of this file whether the Xbox app has read a list: it has not yet
                var time = File.GetLastWriteTimeUtc(file);
                File.WriteAllText(file + ".xlm", json.Serialize(root), new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(file + ".xlm", time);
                File.Replace(file + ".xlm", file, null);
            }
            catch (Exception ex) when (Expected(ex)) { }
        }

        // Another version of the Xbox app may write these differently: then they stay as they are
        private static bool Expected(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException || ex is InvalidCastException || ex is KeyNotFoundException || ex is NullReferenceException;
        }

        private static string Plain(string id) { return (id ?? "").Trim().Trim('{', '}'); }
    }
}
