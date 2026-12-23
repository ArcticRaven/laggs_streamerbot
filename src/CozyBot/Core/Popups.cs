using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    public enum PopupKind { Nudge, Note, Sos }

    public sealed class Popup
    {
        public string Id = Guid.NewGuid().ToString("N");
        public PopupKind Kind;
        public string Text;
        public DateTime Utc = DateTime.UtcNow;
        public string Button;
        internal Action Pressed;
    }

    // Silent cards on her screen, repeated as banners on Home. The helper program draws them;
    // it is started when needed, takes one JSON line per card and exits when idle.
    public sealed class Popups
    {
        const int MaxNotes = 5;
        const int MaxBanners = 30;
        static readonly TimeSpan NotesCountFor = TimeSpan.FromMinutes(5);

        readonly Bot bot;
        readonly List<Popup> banners = new();
        DateTime lastNudgeUtc;
        Process helper;

        public Popups(Bot bot) => this.bot = bot;

        public DateTime? PausedUntilUtc { get; private set; }
        public bool Paused => PausedUntilUtc > DateTime.UtcNow;
        public IReadOnlyList<Popup> Banners => banners;

        // One of her own wordings. Null when it is off or pop-ups are paused.
        public string NudgeWith(string key, params string[] values) =>
            bot.Wording.Pick(key, Platform.Twitch, values) is string text ? Nudge(text) : null;

        // Automatic nudges keep a gap between cards; those in the gap are banners only. Gives the id for Dismiss.
        public string Nudge(string text, string button = null, Action pressed = null)
        {
            if (Paused) return null;
            var popup = new Popup { Kind = PopupKind.Nudge, Text = text, Button = button, Pressed = pressed };
            Keep(popup);
            if (DateTime.UtcNow - lastNudgeUtc < TimeSpan.FromMinutes(bot.Options.Nudges.MinGapMinutes)) return popup.Id;
            lastNudgeUtc = DateTime.UtcNow;
            Draw(popup);
            return popup.Id;
        }

        // The outcome of something she just pressed, so it never waits for the gap.
        public void Answer(string text)
        {
            var popup = new Popup { Kind = PopupKind.Nudge, Text = text };
            Keep(popup);
            Draw(popup);
        }

        // A person sent this one. False when five came in the last minutes.
        public bool Note(string text)
        {
            DateTime since = DateTime.UtcNow - NotesCountFor;
            if (banners.Count(b => b.Kind == PopupKind.Note && b.Utc > since) >= MaxNotes) return false;
            var popup = new Popup { Kind = PopupKind.Note, Text = text };
            Keep(popup);
            if (!Paused) Draw(popup);
            return true;
        }

        // Always shown. A second one is added to the card on screen without a second sound.
        // False when the card couldn't be drawn.
        public bool Sos(string text)
        {
            var popup = new Popup { Kind = PopupKind.Sos, Text = text };
            Keep(popup);
            return Draw(popup);
        }

        public void Test() => Draw(new Popup { Kind = PopupKind.Nudge, Text = "This is where pop-ups will show." });

        void Keep(Popup popup)
        {
            banners.Add(popup);
            if (banners.Count > MaxBanners) banners.RemoveAt(0);
            Changed();
        }

        public void Press(string id)
        {
            Popup popup = banners.Find(b => b.Id == id);
            Dismiss(id);
            popup?.Pressed?.Invoke();
        }

        public void Dismiss(string id)
        {
            if (banners.RemoveAll(b => b.Id == id) > 0) Changed();
        }

        public void Pause(TimeSpan? time)
        {
            PausedUntilUtc = time == null ? null : DateTime.UtcNow + time;
            Changed();
        }

        void Changed() => bot.Web.Push("popups", State());

        public object State() => new
        {
            PausedUntilUtc,
            banners = banners.Select(b => new { b.Id, b.Kind, b.Text, b.Utc, b.Button })
        };

        bool Draw(Popup popup)
        {
            PopupOptions look = bot.Options.Popups;
            byte[] line = Encoding.UTF8.GetBytes(Json.Write(new
            {
                popup.Id, popup.Kind, popup.Text, popup.Button, look.Corner, look.Screen, look.SizePercent, look.Seconds
            }) + "\n");
            try
            {
                Process target = Helper();
                target.StandardInput.BaseStream.Write(line, 0, line.Length);
                target.StandardInput.BaseStream.Flush();
                bot.SetNotice("popups", null);
                return true;
            }
            catch (Exception e) when (e is IOException || e is InvalidOperationException || e is System.ComponentModel.Win32Exception)
            {
                helper = null;
                bot.Log.Error("The pop-up helper didn't answer", e);
                bot.SetNotice("popups", "Pop-ups can’t be shown. Check whether your antivirus blocked CozyBotHelper.exe.");
                return false;
            }
        }

        // The helper prints one JSON line when a card is clicked: {"id","action":"press"|"dismiss"}.
        Process Helper()
        {
            if (helper != null && !helper.HasExited) return helper;
            helper = Process.Start(new ProcessStartInfo(bot.HelperPath, "popups")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
                WorkingDirectory = bot.Root
            });
            helper.OutputDataReceived += (_, e) =>
            {
                if (string.IsNullOrEmpty(e.Data)) return;
                JObject said = JObject.Parse(e.Data);
                bot.Loop.Post(() =>
                {
                    if ((string)said["action"] == "press") Press((string)said["id"]);
                    else Dismiss((string)said["id"]);
                });
            };
            helper.BeginOutputReadLine();
            return helper;
        }

        // Closing its input makes the helper exit.
        public void Stop()
        {
            if (helper != null && !helper.HasExited) helper.StandardInput.Close();
        }
    }
}
