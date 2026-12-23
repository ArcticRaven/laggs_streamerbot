using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using LiteDB;

namespace CozyBot
{
    public enum PurgeKind { Detail, Inactive, ModRecords, Person, Everything }

    public sealed class PurgeChoice
    {
        public PurgeKind What { get; set; }
        public int Months { get; set; }
        public bool OnlyOnce { get; set; }
        public bool ModRecords { get; set; }
        // A viewer key or a login.
        public string Viewer { get; set; }
    }

    // Counts and removes with the same code, so the preview can't differ from what happens.
    sealed class Purge
    {
        const int MaxMonths = 240;

        // Everything else that is stored about one person has the viewer key as its id or in a Viewer field.
        static readonly HashSet<string> Handled = new() { "viewers", "streams", "samples", "attendance", "events", "modlog", "modnotes", "kv" };

        readonly Bot bot;
        readonly PurgeChoice choice;
        readonly bool apply;
        readonly HashSet<string> people = new();
        int rows;

        Purge(Bot bot, PurgeChoice choice, bool apply)
        {
            this.bot = bot;
            this.choice = choice;
            this.apply = apply;
        }

        Store Store => bot.Store;
        DateTime Cutoff => DateTime.UtcNow.AddMonths(-choice.Months);

        public static (int People, int Rows) Run(Bot bot, PurgeChoice choice, bool apply)
        {
            var purge = new Purge(bot, choice, apply);
            if (apply) bot.Store.InTransaction(purge.Work);
            else purge.Work();
            return (purge.people.Count, purge.rows);
        }

        void Work()
        {
            bool forOne = choice.What == PurgeKind.Person || choice.What == PurgeKind.ModRecords && !string.IsNullOrWhiteSpace(choice.Viewer);
            if (!forOne && choice.What != PurgeKind.Everything && (choice.Months < 1 || choice.Months > MaxMonths))
                throw new InvalidValueException($"Pick an age from 1 to {MaxMonths} months.");
            switch (choice.What)
            {
                case PurgeKind.Detail: Detail(); break;
                case PurgeKind.Inactive: RemovePeople(Inactive(), choice.ModRecords); break;
                case PurgeKind.ModRecords when forOne: ModRecordOf(FindKey()); break;
                case PurgeKind.ModRecords: OldModRecords(); break;
                case PurgeKind.Person: Person(FindKey()); break;
                case PurgeKind.Everything: Everything(); break;
            }
        }

        string FindKey()
        {
            string typed = (choice.Viewer ?? "").Trim();
            Viewer viewer = bot.Viewers.Find(typed) ?? bot.Viewers.FindByLogin(typed);
            if (viewer != null) return viewer.Key;
            string login = CozyBot.Viewers.CleanLogin(typed);
            // Someone removed earlier can still have a mod record.
            return Store.ModLog.FindOne(m => m.Viewer == typed || m.Login == login)?.Viewer
                ?? Store.ModNotes.FindOne(n => n.Viewer == typed || n.Login == login)?.Viewer
                ?? throw new InvalidValueException("The bot doesn’t know anyone by that name.");
        }

        void Drop<T>(ILiteCollection<T> from, Expression<Func<T, bool>> which) => rows += apply ? from.DeleteMany(which) : from.Count(which);
        void DropAll<T>(ILiteCollection<T> from) => rows += apply ? from.DeleteAll() : from.Count();

        void Detail()
        {
            DateTime cutoff = Cutoff;
            foreach (StreamRecord stream in Store.Streams.Find(s => s.EndUtc != null && s.StartUtc < cutoff).ToList())
            {
                int id = stream.Id;
                foreach (Attendance row in Store.Attendance.Find(a => a.StreamId == id)) people.Add(row.Viewer);
                Drop(Store.Attendance, a => a.StreamId == id);
                Drop(Store.Samples, s => s.StreamId == id);
            }
        }

        // People who used !forgetme and accounts she left out stay, or the bot would start recording them again.
        List<Viewer> Inactive()
        {
            DateTime cutoff = Cutoff;
            HashSet<string> recorded = choice.ModRecords ? new() : WithModRecord();
            return Store.Viewers.Find(v => v.LastSeenUtc < cutoff).Where(v => v.Counted
                && (!choice.OnlyOnce || v.Streams <= 1)
                && (choice.ModRecords || !v.HasModRecord && !recorded.Contains(v.Key))).ToList();
        }

        HashSet<string> WithModRecord() =>
            new(Store.ModLog.FindAll().Select(m => m.Viewer).Concat(Store.ModNotes.FindAll().Select(n => n.Viewer)));

        void Person(string key)
        {
            Viewer viewer = Store.Viewers.FindById(key);
            bool keepRecord = !choice.ModRecords && (viewer?.HasModRecord == true || WithModRecord().Contains(key));
            RemovePeople(new List<Viewer> { viewer ?? new Viewer { Key = key } }, choice.ModRecords);
            if (keepRecord && viewer != null && apply) Store.Viewers.Insert(OnlyModRecord(viewer));
            if (!apply) return;
            bot.People.SetEditor(key, null, false);
            bot.People.SetEnder(key, null, false);
        }

        static Viewer OnlyModRecord(Viewer viewer) => new()
        {
            Key = viewer.Key, Login = viewer.Login, Name = viewer.Name, OptOut = viewer.OptOut, OptOutUtc = viewer.OptOutUtc, Excluded = viewer.Excluded, NoWelcome = viewer.NoWelcome,
            FirstSeenUtc = DateTime.UtcNow, LastSeenUtc = DateTime.UtcNow,
            Removed = viewer.Removed, Timeouts = viewer.Timeouts, Warnings = viewer.Warnings, Bans = viewer.Bans
        };

        void RemovePeople(List<Viewer> leaving, bool modRecords)
        {
            foreach (Viewer viewer in leaving)
            {
                string key = viewer.Key;
                people.Add(key);
                Drop(Store.Viewers, v => v.Key == key);
                Drop(Store.Attendance, a => a.Viewer == key);
                BlankEvents(key);
                if (apply) bot.Hooks.Forget(key);
                if (!modRecords) continue;
                Drop(Store.ModLog, m => m.Viewer == key);
                Drop(Store.ModNotes, n => n.Viewer == key);
            }
            DropElsewhere();
        }

        // The events stay for the stream's totals, without the name.
        void BlankEvents(string key)
        {
            List<StreamEvent> events = Store.Events.Find(e => e.Viewer == key).ToList();
            rows += events.Count;
            if (!apply || events.Count == 0) return;
            foreach (StreamEvent row in events) row.Viewer = null;
            Store.Events.Update(events);
        }

        void DropElsewhere()
        {
            foreach (string name in Store.CollectionNames.Where(n => !Handled.Contains(n)))
            {
                ILiteCollection<BsonDocument> collection = Store.Of<BsonDocument>(name);
                List<BsonValue> theirs = collection.FindAll().Where(d => IsLeaving(d["_id"]) || IsLeaving(d["Viewer"])).Select(d => d["_id"]).ToList();
                rows += theirs.Count;
                if (apply) foreach (BsonValue id in theirs) collection.Delete(id);
            }
        }

        bool IsLeaving(BsonValue value) => value.IsString && people.Contains(value.AsString);

        void ModRecordOf(string key)
        {
            people.Add(key);
            Drop(Store.ModLog, m => m.Viewer == key);
            Drop(Store.ModNotes, n => n.Viewer == key);
            Viewer viewer = Store.Viewers.FindById(key);
            if (viewer == null || !apply) return;
            viewer.Removed = viewer.Timeouts = viewer.Warnings = viewer.Bans = 0;
            Store.Viewers.Update(viewer);
        }

        // The counts come down with the entries, or the panel would show timeouts it has no entry for.
        void OldModRecords()
        {
            DateTime cutoff = Cutoff;
            ILookup<string, ModEntry> entries = Store.ModLog.Find(m => m.Utc < cutoff).ToLookup(m => m.Viewer);
            ILookup<string, ModNote> notes = Store.ModNotes.Find(n => n.Utc < cutoff).ToLookup(n => n.Viewer);
            foreach (string key in entries.Select(g => g.Key).Union(notes.Select(g => g.Key)))
            {
                people.Add(key);
                Viewer viewer = Store.Viewers.FindById(key);
                if (viewer == null || !apply) continue;
                viewer.Removed = Math.Max(0, viewer.Removed - entries[key].Count(m => m.Action != "watched" && !m.Fine));
                viewer.Timeouts = Math.Max(0, viewer.Timeouts - notes[key].Count(n => n.Kind == "timeout"));
                viewer.Warnings = Math.Max(0, viewer.Warnings - notes[key].Count(n => n.Kind == "warning"));
                viewer.Bans = Math.Max(0, viewer.Bans - notes[key].Count(n => n.Kind == "ban"));
                Store.Viewers.Update(viewer);
            }
            Drop(Store.ModLog, m => m.Utc < cutoff);
            Drop(Store.ModNotes, n => n.Utc < cutoff);
        }

        void Everything()
        {
            List<Viewer> all = Store.Viewers.FindAll().ToList();
            foreach (Viewer viewer in all) people.Add(viewer.Key);
            DropElsewhere();
            DropAll(Store.Attendance);
            DropAll(Store.Samples);
            DropAll(Store.Events);
            DropAll(Store.Streams);
            DropAll(Store.ModLog);
            DropAll(Store.ModNotes);
            DropAll(Store.Of<BsonDocument>("streamfigures"));

            List<Viewer> staying = all.Where(v => !v.Counted).ToList();
            foreach (Viewer viewer in staying) people.Remove(viewer.Key);
            rows += all.Count - staying.Count;
            if (!apply) return;
            foreach (Viewer viewer in all) bot.Hooks.Forget(viewer.Key);
            bot.Hooks.Signal("startOver");
            Store.Viewers.DeleteAll();
            Store.Viewers.Insert(staying.Select(v => new Viewer
            {
                Key = v.Key, Login = v.Login, Name = v.Name, OptOut = v.OptOut, OptOutUtc = v.OptOutUtc, Excluded = v.Excluded, NoWelcome = v.NoWelcome,
                FirstSeenUtc = DateTime.UtcNow, LastSeenUtc = DateTime.UtcNow
            }));
        }
    }
}
