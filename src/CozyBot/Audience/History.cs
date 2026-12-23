using System;
using System.Linq;

namespace CozyBot
{
    // Deleting what is kept about one person.
    public sealed class History
    {
        readonly Bot bot;
        readonly Attendees attendees;

        public History(Bot bot, Attendees attendees)
        {
            this.bot = bot;
            this.attendees = attendees;
        }

        // The key stays, or their next visit would be counted again.
        public void Forget(string key)
        {
            Viewer old = bot.Viewers.Find(key);
            bot.Store.InTransaction(() =>
            {
                Erase(key);
                Viewer bare = Bare(key, old);
                bare.OptOut = true;
                bare.OptOutUtc = DateTime.UtcNow;
                bot.Viewers.Save();
            });
        }

        public void Remember(Viewer viewer)
        {
            viewer.OptOut = false;
            viewer.OptOutUtc = null;
            viewer.FirstSeenUtc = DateTime.UtcNow;
            bot.Viewers.Changed(viewer);
        }

        // A kept mod record needs its counts and a name, so those stay behind.
        public void Remove(string key, bool withModRecord)
        {
            Viewer old = bot.Viewers.Find(key);
            bot.Store.InTransaction(() =>
            {
                Erase(key);
                if (withModRecord)
                {
                    bot.Store.ModLog.DeleteMany(m => m.Viewer == key);
                    bot.Store.ModNotes.DeleteMany(n => n.Viewer == key);
                }
                else if (old.HasModRecord || bot.Store.ModLog.Exists(m => m.Viewer == key) || bot.Store.ModNotes.Exists(n => n.Viewer == key))
                {
                    Viewer bare = Bare(key, old);
                    bare.Login = old.Login;
                    bare.Name = old.Name;
                    bare.FirstSeenUtc = old.FirstSeenUtc;
                    bare.LastSeenUtc = old.LastSeenUtc;
                    bare.OptOut = old.OptOut;
                    bare.OptOutUtc = old.OptOutUtc;
                }
                bot.Viewers.Save();
            });
            bot.People.SetEditor(key, null, false);
            bot.People.SetEnder(key, null, false);
        }

        void Erase(string key)
        {
            attendees.Remove(key);
            bot.Store.Attendance.DeleteMany(a => a.Viewer == key);
            foreach (StreamEvent row in bot.Store.Events.Find(e => e.Viewer == key).ToList())
            {
                row.Viewer = null;
                bot.Store.Events.Update(row);
            }
            bot.Viewers.Remove(key);
            bot.Hooks.Forget(key);
        }

        Viewer Bare(string key, Viewer old)
        {
            Viewer bare = bot.Viewers.See(key, "", "");
            bare.Login = null;
            bare.Name = null;
            if (old == null) return bare;
            bare.Removed = old.Removed;
            bare.Timeouts = old.Timeouts;
            bare.Warnings = old.Warnings;
            bare.Bans = old.Bans;
            bare.Excluded = old.Excluded;
            bare.NoWelcome = old.NoWelcome;
            return bare;
        }
    }
}
