using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CozyBot
{
    // Finds, checks and installs new versions, and goes back to older ones. The loader does the swap itself.
    public sealed class Updater : Module
    {
        const int OldVersionsKept = 2;
        const long SpareBytes = 100 * 1024 * 1024;
        const int UnpackedTimesZip = 4;
        static readonly TimeSpan CheckEvery = TimeSpan.FromHours(12);

        // The loader watches a new version for ten minutes and may still need the old one.
        static readonly TimeSpan CleanUpAfter = TimeSpan.FromMinutes(15);

        UpdateSource source;
        UpdateMemory memory;
        UpdateManifest installed;
        Version app;
        Loop.Timer afterStream;
        bool checking;
        bool later;
        string checkProblem;
        string step;
        int percent;
        string problem;
        object result;

        public Updater(Bot bot, UpdateSource source = null) : base(bot) => this.source = source;

        internal TimeSpan QuietTime { get; set; } = TimeSpan.FromMinutes(2);

        string VersionsFolder => Path.Combine(Bot.Root, "bot", "versions");
        string StagedFolder => Path.Combine(Bot.Root, "bot", "staged");
        string MemoryFile => Path.Combine(Bot.DataFolder, "updates.json");

        public override void Start()
        {
            source ??= UpdateSource.Load(Bot.VersionFolder, Bot.Version);
            memory = UpdateMemory.Load(MemoryFile, Bot.Log);
            installed = UpdateFiles.ReadManifest(Bot.VersionFolder);
            app = AppVersion(Bot.Cph.GetVersion());

            Bot.Started += AfterStart;
            Bot.Live.Started += Push;
            Bot.Live.Ended += Push;
            Bot.Live.Ended += InstallWhenQuiet;
            Bot.Loop.Every(CheckEvery, () => Check(false));
            Bot.Loop.After(CleanUpAfter, DropOldVersions);

            Bot.Web.Get("updates", r => State());
            Bot.Web.Post("updates/check", r => { Check(true); return State(); });
            Bot.Web.Post("updates/install", r => { Install(); return State(); });
            Bot.Web.Post("updates/later", r => { Later(); return State(); });
            Bot.Web.Post("updates/skip", r => { Skip(); return State(); });
            Bot.Web.Post("updates/rollback", r => { GoBack((string)r.Data["version"]); return State(); });
            Bot.Web.Post("updates/import-file", r => { ShowImportFile(); return State(); });
        }

        static Version AppVersion(string text)
        {
            Match match = Regex.Match(text ?? "", @"\d+\.\d+(\.\d+)?");
            if (!match.Success) return null;
            var read = new Version(match.Value);
            return new Version(read.Major, read.Minor, Math.Max(0, read.Build));
        }

        void AfterStart()
        {
            string before = memory.LastVersion;
            PendingSwap swap = memory.Swap;
            if (swap?.To == Bot.Version) Arrived(swap);
            else if (swap != null)
            {
                memory.Add(swap.From, swap.To, "failed");
                result = new { kind = "failed", text = $"The update didn’t work, so you’re back on {Bot.Version}. Nothing was lost." };
            }
            else if (before != null && before != Bot.Version) memory.Add(before, Bot.Version, "wentBack", before + " didn’t keep running");

            memory.Swap = null;
            memory.LastVersion = Bot.Version;
            if (memory.Release != null && !UpdateFiles.IsNewer(memory.Release.Version, Bot.Version)) ForgetRelease();
            Save();
            if (memory.AfterStream) InstallWhenQuiet();
            Check(false);
        }

        void Arrived(PendingSwap swap)
        {
            memory.Add(swap.From, swap.To, swap.Back ? "wentBack" : "updated");
            memory.InstalledUtc = DateTime.UtcNow;
            memory.WaitingForImport = null;
            // Otherwise the card would offer the version she just left.
            if (swap.Back) memory.Skipped = swap.From;
            result = new { kind = swap.Back ? "wentBack" : "updated", text = (swap.Back ? "Back on " : "Updated to ") + Bot.Version };
        }

        void ForgetRelease()
        {
            memory.Release = null;
            memory.AfterStream = false;
        }

        void Save() => Json.WriteFile(MemoryFile, memory);

        void Push() => Bot.Web.Push("updates", State());

        void Changed()
        {
            Save();
            Push();
        }

        // Quiet when it fails, unless she asked. A version she already said yes to isn't replaced by another.
        internal void Check(bool asked)
        {
            if (!source.IsSetUp || checking || step != null || memory.AfterStream) return;
            checking = true;
            checkProblem = null;
            Changed();
            Bot.Loop.Background(source.Latest, Checked, e =>
            {
                checking = false;
                if (asked) checkProblem = "The update page didn’t answer. The bot will look again later.";
                Bot.Log.Warn("Couldn't check for updates: " + e.Message);
                Changed();
            });
        }

        void Checked(UpdateRelease release)
        {
            checking = false;
            memory.CheckedUtc = DateTime.UtcNow;
            if (release == null || !UpdateFiles.IsNewer(release.Version, Bot.Version)) ForgetRelease();
            else
            {
                if (release.Version != memory.Release?.Version) later = false;
                memory.Release = release;
            }
            Changed();
        }

        internal void Later()
        {
            later = true;
            memory.AfterStream = false;
            Changed();
        }

        internal void Skip()
        {
            memory.Skipped = memory.Release?.Version;
            memory.AfterStream = false;
            Changed();
        }

        // While she is live this only remembers her yes.
        internal void Install()
        {
            if (memory.Release == null) throw new InvalidValueException("There is no new version to install.");
            if (step != null) return;
            problem = null;
            if (Bot.Live.IsLive) memory.AfterStream = true;
            else Prepare();
            Changed();
        }

        void InstallWhenQuiet()
        {
            if (!memory.AfterStream) return;
            afterStream?.Cancel();
            afterStream = Bot.Loop.After(QuietTime, () =>
            {
                if (memory.AfterStream && !Bot.Live.IsLive && step == null) Install();
            });
        }

        void Prepare()
        {
            UpdateRelease release = memory.Release;
            long dataBytes = Store.SizeBytes;
            memory.AfterStream = false;
            step = "downloading";
            percent = 0;
            Bot.Loop.Background(() => FetchAndCheck(release, dataBytes), CopyAndSwap, Refused);
        }

        // Runs off the loop.
        UpdateManifest FetchAndCheck(UpdateRelease release, long dataBytes)
        {
            ClearStaged();
            Directory.CreateDirectory(StagedFolder);
            source.Download(release, StagedFolder, ProgressReporter(release));

            Report("checking");
            UpdateManifest manifest = UpdateFiles.ReadSigned(StagedFolder, source.PublicKey);
            // An old signed release under a new number would otherwise pass every check.
            if (manifest.Version != release.Version) throw UpdateRefusedException.Unchecked("the manifest is for " + manifest.Version);
            UpdateFiles.CheckZip(Path.Combine(StagedFolder, UpdateFiles.ZipName(manifest.Version)), manifest);
            CheckFit(manifest, dataBytes);

            Report("unpacking");
            UpdateFiles.Unpack(StagedFolder, manifest, Path.Combine(VersionsFolder, manifest.Version));
            ClearStaged();
            return manifest;
        }

        Action<long> ProgressReporter(UpdateRelease release)
        {
            long size = Math.Max(1, release.ZipSize);
            int shown = 0;
            return bytes =>
            {
                int now = (int)Math.Min(100, bytes * 100 / size);
                if (now < shown + 5) return;
                shown = now;
                Bot.Loop.Post(() => { percent = now; Push(); });
            };
        }

        void Report(string next) => Bot.Loop.Post(() => { step = next; Push(); });

        void ClearStaged()
        {
            if (Directory.Exists(StagedFolder)) Directory.Delete(StagedFolder, true);
        }

        void CheckFit(UpdateManifest manifest, long dataBytes)
        {
            if (manifest.MinLoader > Bot.LoaderVersion && !manifest.Files.Keys.Any(f => f.StartsWith("actions/", StringComparison.Ordinal)))
                throw new UpdateRefusedException("This version needs a newer CozyBot action in Streamer.bot, and it didn’t come with one. Nothing changed.",
                    "needs loader " + manifest.MinLoader);
            if (app != null && AppVersion(manifest.MinStreamerBot) is Version oldest && app < oldest)
                throw new UpdateRefusedException($"This version needs Streamer.bot {oldest} or newer, and you have {app}. Update Streamer.bot first.",
                    "Streamer.bot is too old");
            long needed = manifest.ZipSize * UnpackedTimesZip + dataBytes * 2 + SpareBytes;
            if (new DriveInfo(Path.GetPathRoot(Bot.Root)).AvailableFreeSpace < needed)
                throw new UpdateRefusedException("There isn’t enough free space on this drive for the update. Nothing changed.", "needs " + needed + " bytes");
        }

        void CopyAndSwap(UpdateManifest manifest)
        {
            step = null;
            if (manifest.MinLoader > Bot.LoaderVersion)
            {
                memory.WaitingForImport = manifest.Version;
                Changed();
                return;
            }
            if (Bot.Live.IsLive)
            {
                memory.AfterStream = true;
                Changed();
                return;
            }
            step = "copying";
            try { CopyData(manifest); }
            catch (Exception e) { Refused(e); return; }
            step = "switching";
            SwapTo(manifest.Version, false);
        }

        void CopyData(UpdateManifest manifest)
        {
            Bot.Viewers.Save();
            string copy = Store.Backup("before-" + manifest.Version);
            if (manifest.DbBreaking) Store.AddBreakingStep(manifest.DbSchema, copy);
        }

        void SwapTo(string version, bool back)
        {
            memory.Swap = new PendingSwap { From = Bot.Version, To = version, Back = back };
            Changed();
            Bot.SwapTo(version);
        }

        void Refused(Exception e)
        {
            var refused = e as UpdateRefusedException;
            problem = refused?.Message ?? (step == "downloading" ? "The download didn’t finish." : "The update couldn’t be finished.")
                + " Nothing changed, and you can try again.";
            step = null;
            Bot.Log.Error("The update was not installed. " + refused?.Detail, refused == null ? e : null);
            memory.Add(Bot.Version, memory.Release?.Version, "refused", refused?.Detail ?? e.Message);
            Changed();
            Bot.Loop.Background(() => { ClearStaged(); return true; }, null);
        }

        // Older versions still on this PC, newest first.
        IEnumerable<string> OlderVersions() => new DirectoryInfo(VersionsFolder).GetDirectories()
            .Select(d => d.Name)
            .Where(n => UpdateFiles.ParseVersion(n) != null && UpdateFiles.IsNewer(Bot.Version, n))
            .OrderByDescending(UpdateFiles.ParseVersion);

        internal void GoBack(string version)
        {
            if (!OlderVersions().Take(OldVersionsKept).Contains(version)) throw new InvalidValueException("That version isn’t on this PC any more.");
            if (step != null) throw new InvalidValueException("An update is running. Wait for it to finish.");
            Store.BreakingStep needed = CopyNeededBy(version);
            if (needed != null && !Directory.Exists(Path.Combine(Store.BackupFolder, needed.Copy)))
                throw new InvalidValueException("Going back needs the copy made before the update, and that copy is gone.");
            memory.AfterStream = false;
            step = "switching";
            SwapTo(version, true);
        }

        Store.BreakingStep CopyNeededBy(string version) =>
            Store.BreakingStepAfter(UpdateFiles.ReadManifest(Path.Combine(VersionsFolder, version))?.DbSchema ?? 1);

        void DropOldVersions()
        {
            var keep = new HashSet<string>(OlderVersions().Take(OldVersionsKept));
            foreach (string name in new[] { "current.txt", "previous.txt" })
            {
                string file = Path.Combine(Bot.Root, "bot", name);
                if (File.Exists(file)) keep.Add(File.ReadAllText(file).Trim());
            }
            List<string> old = OlderVersions().Where(v => !keep.Contains(v)).ToList();
            if (old.Count == 0) return;
            Bot.Loop.Background(() =>
            {
                foreach (string version in old) Directory.Delete(Path.Combine(VersionsFolder, version), true);
                return true;
            }, null, e => Bot.Log.Warn("An old version couldn't be deleted: " + e.Message));
        }

        // The loader's number goes up with every change to the action, so it stands for both.
        string ImportFile()
        {
            foreach (string version in new[] { memory.WaitingForImport, Bot.Version })
            {
                if (version == null) continue;
                string folder = Path.Combine(VersionsFolder, version), actions = Path.Combine(folder, "actions");
                UpdateManifest manifest = version == Bot.Version ? installed : UpdateFiles.ReadManifest(folder);
                if (manifest != null && Math.Max(manifest.MinLoader, manifest.ActionsVersion) > Bot.LoaderVersion && Directory.Exists(actions))
                    return Directory.GetFiles(actions).FirstOrDefault();
            }
            return null;
        }

        void ShowImportFile()
        {
            string file = ImportFile() ?? throw new InvalidValueException("There is nothing to import right now.");
            Process.Start("explorer.exe", "/select,\"" + file + "\"")?.Dispose();
        }

        bool NeedsRestart() => installed?.NeedsRestart == true && memory.InstalledUtc is DateTime at
            && Process.GetCurrentProcess().StartTime.ToUniversalTime() < at;

        string AppNote() => app != null && AppVersion(installed?.TestedStreamerBot) is Version tested && app > tested
            ? $"Streamer.bot {app} is newer than the one this version was tried with ({tested}). If something acts up, open Settings and run “Is everything connected?”."
            : null;

        internal object State()
        {
            UpdateRelease release = memory.Release;
            string import = ImportFile();
            return new
            {
                Bot.Version,
                setUp = source.IsSetUp,
                setUpNote = source.IsSetUp ? null : "Updates aren’t set up yet.",
                checking,
                memory.CheckedUtc,
                checkProblem,
                available = release == null ? null : new { release.Version, release.Notes, later, skipped = memory.Skipped == release.Version },
                live = Bot.Live.IsLive,
                memory.AfterStream,
                step,
                percent,
                problem,
                result,
                whatsNew = installed?.Notes,
                importFile = import == null ? null : Path.GetFileName(import),
                importFirst = memory.WaitingForImport != null && import != null,
                needsRestart = NeedsRestart(),
                appNote = AppNote(),
                older = OlderVersions().Take(OldVersionsKept).Select(v => new { version = v, putsBackCopy = CopyNeededBy(v)?.Copy }),
                memory.History
            };
        }
    }
}
