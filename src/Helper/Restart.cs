using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace CozyBot.Helper
{
    // Restarts the Streamer.bot in this folder and no other.
    sealed class Restart
    {
        const int FirstPort = 7676;
        const int PortsTried = 6;
        static readonly TimeSpan ForWindow = TimeSpan.FromSeconds(5);
        static readonly TimeSpan ForSwitch = TimeSpan.FromSeconds(10);
        static readonly TimeSpan ForKill = TimeSpan.FromSeconds(5);
        static readonly TimeSpan ForBot = TimeSpan.FromMinutes(3);

        readonly string app = Path.Combine(Program.Root, "Streamer.bot", "Streamer.bot.exe");
        readonly string logs = Path.Combine(Program.Root, "data", "logs");
        readonly HttpClient http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(3) };
        readonly IProgress<string> progress;
        string appPath;
        bool unreadable;

        public Restart(IProgress<string> progress) => this.progress = progress;

        public (bool Good, string Text) Run()
        {
            if (!File.Exists(app)) return (false, "Streamer.bot.exe isn’t in " + Path.GetDirectoryName(app) + ".");
            appPath = Native.FinalPath(app);

            if (Running().Count > 0)
            {
                AskToSave();
                progress.Report("Closing Streamer.bot…");
                End();
            }
            if (Running().Count > 0)
                return (false, "Streamer.bot wouldn’t close, so it wasn’t started again. If it runs as administrator, close it yourself and try again.");
            if (unreadable)
                return (false, "Windows won’t say which Streamer.bot is running, so nothing was started. Close it yourself and try again.");

            progress.Report("Starting Streamer.bot…");
            Launch();
            return WaitForBot();
        }

        List<Process> Running()
        {
            unreadable = false;
            var ours = new List<Process>();
            foreach (Process process in Process.GetProcessesByName("Streamer.bot"))
            {
                bool? same = IsOurs(process.Id);
                if (same == true) ours.Add(process);
                else if (same == null && Exists(process.Id)) unreadable = true;
            }
            return ours;
        }

        bool? IsOurs(int processId)
        {
            string path = Native.PathOf(processId);
            if (path == null) return null;
            try { return string.Equals(Native.FinalPath(path), appPath, StringComparison.OrdinalIgnoreCase); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        static bool Exists(int processId) => Process.GetProcesses().Any(p => p.Id == processId);

        bool GoneWithin(TimeSpan time)
        {
            var clock = Stopwatch.StartNew();
            while (Running().Count > 0)
            {
                if (clock.Elapsed > time) return false;
                Thread.Sleep(250);
            }
            return true;
        }

        void End()
        {
            foreach (Process process in Running()) Try(() => process.CloseMainWindow());
            if (GoneWithin(ForWindow)) return;
            Try(() => Process.Start(new ProcessStartInfo(app, "/shutdown") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(app) }));
            if (GoneWithin(ForSwitch)) return;
            // Also ends the /shutdown call when a frozen Streamer.bot never answered it.
            foreach (Process process in Running()) Try(process.Kill);
            GoneWithin(ForKill);
        }

        // It may have closed in between, or Windows may refuse. Run looks again before it starts anything.
        static void Try(Action work)
        {
            try { work(); }
            catch (Exception e) when (e is InvalidOperationException || e is Win32Exception) { }
        }

        // Closing normally saves too. This is for a frozen window with a bot that still answers.
        void AskToSave()
        {
            string keyFile = Path.Combine(Program.Root, "data", "panel.key");
            if (BotPort() is not int port || !File.Exists(keyFile)) return;
            using var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/api/save");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", File.ReadAllText(keyFile).Trim());
            try { http.SendAsync(request).GetAwaiter().GetResult().Dispose(); }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException) { }
        }

        int? BotPort()
        {
            int?[] found = Task.WhenAll(Enumerable.Range(FirstPort, PortsTried).Select(Answers)).GetAwaiter().GetResult();
            return found.FirstOrDefault(p => p != null);
        }

        async Task<int?> Answers(int port)
        {
            try
            {
                using HttpResponseMessage reply = await http.GetAsync($"http://127.0.0.1:{port}/ping").ConfigureAwait(false);
                return reply.StatusCode == HttpStatusCode.NoContent ? port : null;
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException) { return null; }
        }

        // Explorer runs as the normal user, so going through it drops administrator rights.
        void Launch()
        {
            using WindowsIdentity me = WindowsIdentity.GetCurrent();
            bool elevated = new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
            var start = elevated ? new ProcessStartInfo("explorer.exe", "\"" + app + "\"") : new ProcessStartInfo(app);
            start.UseShellExecute = true;
            start.WorkingDirectory = Path.GetDirectoryName(app);
            Process.Start(start);
        }

        (bool, string) WaitForBot()
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < ForBot)
            {
                if (BotPort() != null) return (true, "Back up and running.");
                Thread.Sleep(500);
            }
            string problem = Running().Count > 0
                ? "Streamer.bot is open, but the bot inside it isn’t answering."
                : "Streamer.bot didn’t stay open.";
            return (false, problem + " The log is in " + logs + ".");
        }
    }
}
