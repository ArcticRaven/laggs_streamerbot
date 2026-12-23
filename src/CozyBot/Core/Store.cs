using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LiteDB;

namespace CozyBot
{
    public sealed class Store : IDisposable
    {
        const int Schema = 1;
        const int BackupsKept = 5;

        readonly string folder;
        readonly string file;
        LiteDatabase db;

        public Store(string dataFolder)
        {
            folder = dataFolder;
            file = Path.Combine(folder, "bot.db");
        }

        public string LoadProblem { get; private set; }
        public string BackupFolder => Path.Combine(folder, "backups");
        public long SizeBytes => new FileInfo(file).Length;

        public ILiteCollection<Viewer> Viewers => db.GetCollection<Viewer>("viewers");
        public ILiteCollection<StreamRecord> Streams => db.GetCollection<StreamRecord>("streams");
        public ILiteCollection<Sample> Samples => db.GetCollection<Sample>("samples");
        public ILiteCollection<Attendance> Attendance => db.GetCollection<Attendance>("attendance");
        public ILiteCollection<StreamEvent> Events => db.GetCollection<StreamEvent>("events");
        public ILiteCollection<ModEntry> ModLog => db.GetCollection<ModEntry>("modlog");
        public ILiteCollection<ModNote> ModNotes => db.GetCollection<ModNote>("modnotes");
        public ILiteCollection<T> Of<T>(string name) => db.GetCollection<T>(name);

        public void Open()
        {
            Directory.CreateDirectory(BackupFolder);
            PutBackChosenCopy();
            try
            {
                OpenFile();
                UndoBreakingUpgrade();
            }
            catch (Exception e) when (e is LiteException || e is InvalidCastException || e is FormatException)
            {
                db?.Dispose();
                string aside = Path.Combine(folder, "bot-damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".db");
                File.Move(file, aside);
                File.Delete(Path.Combine(folder, "bot-log.db"));
                FileInfo backup = NewestBackup();
                if (backup != null) File.Copy(backup.FullName, file);
                LoadProblem = "The database couldn't be opened. " + (backup == null
                    ? "There was no backup, so the bot started a new one."
                    : "The backup from " + backup.LastWriteTime.ToString("g") + " is in use.");
                OpenFile();
            }
        }

        void OpenFile()
        {
            db = new LiteDatabase(new ConnectionString { Filename = file }, new BsonMapper { EmptyStringToNull = false, TrimWhitespace = false });
            db.UtcDate = true;
            Upgrade();
        }

        void Upgrade()
        {
            if (db.UserVersion >= Schema) return;
            Viewers.EnsureIndex(v => v.Login);
            Viewers.EnsureIndex(v => v.LastSeenUtc);
            Samples.EnsureIndex(s => s.StreamId);
            Attendance.EnsureIndex(a => a.StreamId);
            Attendance.EnsureIndex(a => a.Viewer);
            Events.EnsureIndex(e => e.StreamId);
            Events.EnsureIndex(e => e.Viewer);
            ModLog.EnsureIndex(m => m.Viewer);
            ModNotes.EnsureIndex(n => n.Viewer);
            db.UserVersion = Schema;
        }

        public void InTransaction(Action work)
        {
            db.BeginTrans();
            try { work(); db.Commit(); }
            catch { db.Rollback(); throw; }
        }

        public T GetState<T>(string name, T fallback = default)
        {
            BsonDocument row = db.GetCollection("kv").FindById(name);
            return row == null ? fallback : Json.Read<T>(row["value"].AsString);
        }

        public void SetState<T>(string name, T value) =>
            db.GetCollection("kv").Upsert(new BsonDocument { ["_id"] = name, ["value"] = Json.Write(value) });

        // Copies the database, options and wording. Closing first gives a complete file.
        public string Backup(string label)
        {
            string target = Path.Combine(BackupFolder, label + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(target);
            Close();
            try { File.Copy(file, Path.Combine(target, "bot.db")); }
            finally { OpenFile(); }
            foreach (string name in new[] { "settings.json", "messages.json" })
            {
                string source = Path.Combine(folder, name);
                if (File.Exists(source)) File.Copy(source, Path.Combine(target, name));
            }
            DropOldBackups(label);
            return target;
        }

        void DropOldBackups(string label)
        {
            List<string> same = Directory.GetDirectories(BackupFolder).Where(d => KindOf(Path.GetFileName(d)) == KindOf(label)).ToList();
            same.Sort((a, b) => Directory.GetCreationTimeUtc(b).CompareTo(Directory.GetCreationTimeUtc(a)));
            for (int i = BackupsKept; i < same.Count; i++) Directory.Delete(same[i], true);
        }

        // A copy from before a purge must not push out one from before an update.
        static string KindOf(string name) => name.StartsWith("before-purge", StringComparison.Ordinal) ? "before-purge" : name.Split('-')[0];

        FileInfo NewestBackup()
        {
            FileInfo newest = null;
            foreach (string copy in Directory.GetFiles(BackupFolder, "bot.db", SearchOption.AllDirectories))
            {
                var info = new FileInfo(copy);
                if (newest == null || info.LastWriteTimeUtc > newest.LastWriteTimeUtc) newest = info;
            }
            return newest;
        }

        public IEnumerable<string> CollectionNames => db.GetCollectionNames().ToList();

        // LiteDB keeps the old file next to the new one, with everything that was just deleted.
        public void Compact()
        {
            db.Rebuild();
            File.Delete(Path.Combine(folder, "bot-backup.db"));
        }

        public sealed class Copy
        {
            public string Name;
            public DateTime Utc;
            public long SizeBytes;
        }

        // Newest first.
        public List<Copy> Copies() => new DirectoryInfo(BackupFolder).GetDirectories()
            .Where(d => File.Exists(Path.Combine(d.FullName, "bot.db")))
            .Select(d => new Copy { Name = d.Name, Utc = d.CreationTimeUtc, SizeBytes = d.GetFiles().Sum(f => f.Length) })
            .OrderByDescending(c => c.Utc).ToList();

        public void DeleteCopy(string name) => Directory.Delete(Path.Combine(BackupFolder, name), true);

        // Null when the copy can be used, otherwise the reason it can't.
        public string ProblemWith(string copy)
        {
            string path = Path.Combine(BackupFolder, copy, "bot.db");
            try
            {
                using var opened = new LiteDatabase(new ConnectionString { Filename = path, ReadOnly = true });
                return BreakingStepAfter(Schema, opened.UserVersion) == null ? null : "That copy was made by a newer version of the bot.";
            }
            catch (Exception e) when (e is LiteException || e is IOException || e is InvalidCastException) { return "That copy can’t be read."; }
        }

        string ChosenFile => Path.Combine(folder, "restore.txt");

        // Takes effect the next time the bot starts, before anything has been read into memory.
        public void ChooseCopy(string name) => Json.WriteText(ChosenFile, name);

        void PutBackChosenCopy()
        {
            if (!File.Exists(ChosenFile)) return;
            string copy = Path.Combine(BackupFolder, File.ReadAllText(ChosenFile).Trim());
            File.Delete(ChosenFile);
            string aside = PutBackDatabase(copy);
            foreach (string name in new[] { "settings.json", "messages.json" })
            {
                string current = Path.Combine(folder, name), wanted = Path.Combine(copy, name);
                if (File.Exists(current)) File.Move(current, Path.Combine(aside, name));
                File.Delete(current + ".good");
                if (File.Exists(wanted)) File.Copy(wanted, current);
            }
            DropOldBackups("replaced");
        }

        // Returns the folder that now holds the database that was in use.
        string PutBackDatabase(string copy)
        {
            string fresh = file + ".new", aside = Path.Combine(BackupFolder, "replaced-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            File.Copy(Path.Combine(copy, "bot.db"), fresh, true);
            Directory.CreateDirectory(aside);
            foreach (string name in new[] { "bot.db", "bot-log.db" })
                if (File.Exists(Path.Combine(folder, name))) File.Move(Path.Combine(folder, name), Path.Combine(aside, name));
            File.Move(fresh, file);
            return aside;
        }

        // An update after which older versions can't read the database, and the copy made just before it.
        public sealed class BreakingStep
        {
            public int Schema;
            public string Copy;
        }

        string StepsFile => Path.Combine(folder, "breaking-updates.json");

        List<BreakingStep> BreakingSteps() =>
            File.Exists(StepsFile) ? Json.Read<List<BreakingStep>>(File.ReadAllText(StepsFile)) : new List<BreakingStep>();

        public void AddBreakingStep(int schema, string copy)
        {
            List<BreakingStep> steps = BreakingSteps();
            steps.RemoveAll(s => s.Schema >= schema);
            steps.Add(new BreakingStep { Schema = schema, Copy = Path.GetFileName(copy) });
            Json.WriteFile(StepsFile, steps);
        }

        // The copy a version with this schema needs before it can read the current database, or null.
        public BreakingStep BreakingStepAfter(int schema) => BreakingStepAfter(schema, db.UserVersion);

        BreakingStep BreakingStepAfter(int schema, int inUse) =>
            BreakingSteps().Where(s => s.Schema > schema && s.Schema <= inUse).OrderBy(s => s.Schema).FirstOrDefault();

        void UndoBreakingUpgrade()
        {
            BreakingStep step = BreakingStepAfter(Schema);
            if (step == null) return;
            string copy = Path.Combine(BackupFolder, step.Copy);
            if (!Directory.Exists(copy))
            {
                LoadProblem = "A newer version changed the database, and the copy from before that is gone. Some things may be missing.";
                return;
            }
            Close();
            PutBackDatabase(copy);
            DropOldBackups("replaced");
            OpenFile();
        }

        void Close()
        {
            db?.Dispose();
            db = null;
        }

        public void Dispose() => Close();
    }
}
