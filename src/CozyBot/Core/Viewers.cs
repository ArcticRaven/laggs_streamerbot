using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    // Viewer rows in use stay in memory and are saved together every 30 seconds.
    public sealed class Viewers
    {
        readonly Store store;
        readonly Dictionary<string, Viewer> cache = new();
        readonly HashSet<string> dirty = new();

        public Viewers(Store store) => this.store = store;

        public Viewer Find(string key)
        {
            if (cache.TryGetValue(key, out Viewer viewer)) return viewer;
            viewer = store.Viewers.FindById(key);
            if (viewer != null) cache[key] = viewer;
            return viewer;
        }

        public Viewer FindByLogin(string login)
        {
            login = CleanLogin(login);
            // A name can be on several rows: old owners keep it until they are seen again, and YouTube has its own.
            return cache.Values.Where(v => v.Login == login)
                .Concat(store.Viewers.Find(v => v.Login == login).ToList().Select(Keep).Where(v => v.Login == login))
                .OrderBy(v => v.Platform != Platform.Twitch).ThenByDescending(v => v.LastSeenUtc)
                .FirstOrDefault();
        }

        Viewer Keep(Viewer viewer)
        {
            if (cache.TryGetValue(viewer.Key, out Viewer cached)) return cached;
            return cache[viewer.Key] = viewer;
        }

        public Viewer See(string key, string login, string name)
        {
            DateTime now = DateTime.UtcNow;
            Viewer viewer = Find(key) ?? (cache[key] = new Viewer { Key = key, FirstSeenUtc = now });
            if (!viewer.OptOut)
            {
                viewer.Login = CleanLogin(login);
                viewer.Name = string.IsNullOrEmpty(name) ? login : name;
                viewer.LastSeenUtc = now;
            }
            dirty.Add(key);
            return viewer;
        }

        public void Changed(Viewer viewer) => dirty.Add(viewer.Key);

        public void Save()
        {
            if (dirty.Count == 0) return;
            store.Viewers.Upsert(dirty.Where(cache.ContainsKey).Select(k => cache[k]).ToList());
            dirty.Clear();
        }

        // Call after the database changed underneath: purge, restore, removal.
        public void Forget()
        {
            cache.Clear();
            dirty.Clear();
        }

        public void Remove(string key)
        {
            cache.Remove(key);
            dirty.Remove(key);
            store.Viewers.Delete(key);
        }

        public static string CleanLogin(string login) => (login ?? "").Trim().TrimStart('@').ToLowerInvariant();
    }
}
