using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace CozyBot
{
    // Restarting, starting with Windows, the logs and the report for whoever looks after the bot.
    public sealed class Upkeep : Module
    {
        const int ReportLines = 50;
        const int Minimized = 7;
        static readonly Regex Word = new(@"\w+");
        static readonly Regex AccountKey = new(@"\b(tw|yt):[\w-]+");

        public Upkeep(Bot bot) : base(bot) { }

        internal string StartupFolder { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        string Shortcut => Path.Combine(StartupFolder, "Streamer.bot (CozyBot).lnk");

        public override void Start()
        {
            Bot.Web.Post("restart/bot", r => { Bot.SwapTo(Bot.Version); return new { ok = true }; });
            Bot.Web.Post("restart/streamerbot", r => { RestartApp(); return new { ok = true }; });
            // The restart helper asks for this before it closes Streamer.bot.
            Bot.Web.Post("save", r => { SaveAll(); return new { ok = true }; });
            Bot.Web.Get("startup", r => Startup());
            Bot.Web.Post("startup", r => { SetStartup((bool?)r.Data["on"] == true); return Startup(); });
            Bot.Web.Post("logs/open", r => { OpenLogs(); return new { ok = true }; });
            Bot.Web.Get("report", r =>
            {
                Func<string> make = Report();
                return Bot.Loop.Later(() => new { text = make() });
            });
        }

        void SaveAll()
        {
            Bot.Viewers.Save();
            Bot.Live.Save();
        }

        void RestartApp()
        {
            // UseShellExecute, or the helper would inherit Streamer.bot's open handles and keep them after it closes.
            try { Process.Start(new ProcessStartInfo(Bot.HelperPath, "restart") { UseShellExecute = true, WorkingDirectory = Bot.Root })?.Dispose(); }
            catch (Win32Exception e)
            {
                Bot.Log.Error("The restart helper didn't start", e);
                throw new InvalidValueException("The restart helper didn’t start. Close Streamer.bot yourself and open it again.");
            }
        }

        void OpenLogs() => Process.Start(new ProcessStartInfo(Bot.Log.Folder) { UseShellExecute = true })?.Dispose();

        object Startup() => new { on = File.Exists(Shortcut) };

        internal void SetStartup(bool on)
        {
            if (!on) { File.Delete(Shortcut); return; }
            string folder = Path.Combine(Bot.Root, "Streamer.bot");
            object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            object link = Call(shell, "CreateShortcut", BindingFlags.InvokeMethod, Shortcut);
            Call(link, "TargetPath", BindingFlags.SetProperty, Path.Combine(folder, "Streamer.bot.exe"));
            Call(link, "WorkingDirectory", BindingFlags.SetProperty, folder);
            Call(link, "WindowStyle", BindingFlags.SetProperty, Minimized);
            Call(link, "Save", BindingFlags.InvokeMethod);
            Marshal.FinalReleaseComObject(link);
            Marshal.FinalReleaseComObject(shell);
        }

        static object Call(object target, string member, BindingFlags kind, params object[] args) =>
            target.GetType().InvokeMember(member, kind, null, target, args);

        // Gathers on the loop. The returned part reads the log and may run anywhere.
        internal Func<string> Report()
        {
            Bot.Viewers.Save();
            HashSet<string> names = Names();
            string head = string.Join("\r\n",
                "CozyBot " + Bot.Version + ", action " + Bot.LoaderVersion,
                "Streamer.bot " + Bot.Cph.GetVersion(),
                Environment.OSVersion + ", .NET " + Environment.Version,
                "Database " + Store.SizeBytes / 1024 + " KB, live: " + (Bot.Live.IsLive ? "yes" : "no"),
                "");
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return () =>
            {
                string log = string.Join("\r\n", Bot.Log.Tail(ReportLines));
                return head + "\r\n" + WithoutNames(log.Replace(profile, "(home)"), names);
            };
        }

        HashSet<string> Names()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Environment.UserName, Environment.MachineName };
            foreach (Viewer viewer in Store.Viewers.FindAll()) names.UnionWith(new[] { viewer.Login, viewer.Name, viewer.UserId });
            foreach (Person person in new[] { Bot.Twitch.Broadcaster, Bot.Twitch.BotAccount })
                if (person != null) names.UnionWith(new[] { person.Login, person.Name, person.Id });
            names.UnionWith(Bot.People.Editors.Values.Concat(Bot.People.Enders.Values));
            var youTube = Bot.People.YouTubeOwner();
            if (youTube != null) names.UnionWith(new[] { youTube.UserId, youTube.UserLogin, youTube.UserName });
            names.RemoveWhere(string.IsNullOrWhiteSpace);
            return names;
        }

        // Most names are one word and are looked up. YouTube names can hold spaces and dashes, so those are searched for.
        static string WithoutNames(string log, HashSet<string> names)
        {
            foreach (string name in names.Where(n => Word.Match(n).Length != n.Length).OrderByDescending(n => n.Length))
                if (log.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                    log = Regex.Replace(log, Regex.Escape(name), "(name)", RegexOptions.IgnoreCase);
            log = AccountKey.Replace(log, "(name)");
            return Word.Replace(log, m => names.Contains(m.Value) ? "(name)" : m.Value);
        }
    }
}
