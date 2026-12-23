using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    public enum Voice
    {
        Automatic,   // welcomes, thanks, reminders: silent while muted
        Viewer,      // answers to viewers: silent while muted
        Tool         // answers to Laggieo, Mods and Editors: always sent
    }

    // The only place chat is sent from. One line is on its way at a time.
    public sealed class Chat
    {
        const int TwitchLength = 480;
        const int YouTubeLength = 200;
        const int MaxWaiting = 50;
        const int PerWindowAsMod = 90;
        static readonly TimeSpan Window = TimeSpan.FromSeconds(30);

        readonly Bot bot;
        readonly Queue<Line> waiting = new();
        readonly Queue<DateTime> sent = new();
        (string Text, DateTime Utc) lastTwitch;
        (string Text, DateTime Utc) lastYouTube;
        DateTime mutedAtUtc;
        bool sending;

        sealed class Line
        {
            public Platform Platform;
            public string Text;
            public string ReplyTo;
            public Voice Voice;
        }

        public Chat(Bot bot) => this.bot = bot;

        // Set by the mute commands. MaxValue means until the next stream starts.
        public DateTime? MutedUntilUtc { get; private set; }
        public bool Muted => MutedUntilUtc > DateTime.UtcNow;

        // Twitch allows 100 messages in 30 seconds when the sending account is a mod or the broadcaster, otherwise 20.
        public int PerWindow { get; set; } = 18;
        int Limit => bot.Twitch.IsMod(bot.Twitch.BotAccount?.Id) || !bot.Options.General.UseBotAccount || bot.Twitch.BotAccount == null ? PerWindowAsMod : PerWindow;

        public void Start()
        {
            MutedUntilUtc = bot.Store.GetState<DateTime?>("mutedUntil");
            mutedAtUtc = bot.Store.GetState<DateTime>("mutedAt");
            // Also runs when a stream continues after a drop or a restart.
            bot.Live.Started += () =>
            {
                if (MutedUntilUtc == DateTime.MaxValue && bot.Live.Stream.StartUtc > mutedAtUtc) Mute(null);
            };
        }

        public void Mute(DateTime? untilUtc)
        {
            MutedUntilUtc = untilUtc;
            mutedAtUtc = DateTime.UtcNow;
            bot.Store.SetState("mutedUntil", untilUtc);
            bot.Store.SetState("mutedAt", mutedAtUtc);
            bot.Live.Record(untilUtc == null ? "unmuted" : "muted");
            bot.Web.Push("chat", State());
        }

        public object State() => new { Muted, MutedUntilUtc };

        // Sends one of the message's variants. False when it is off or can't be filled in.
        public bool Say(string key, Voice voice, params string[] values) => SayOn(Platform.Twitch, key, voice, values);

        public bool SayOn(Platform platform, string key, Voice voice, params string[] values)
        {
            string text = bot.Wording.Pick(key, platform, values);
            if (text == null) return false;
            Send(platform, text, voice);
            return true;
        }

        public void Reply(ChatMessage to, string key, params string[] values)
        {
            string text = bot.Wording.Pick(key, to.Platform, values);
            if (text != null) ReplyText(to, text);
        }

        public void ReplyText(ChatMessage to, string text)
        {
            Voice voice = to.Is(Roles.Streamer | Roles.Mod | Roles.Editor) ? Voice.Tool : Voice.Viewer;
            Send(to.Platform, text, voice, to.Id);
        }

        public void Send(Platform platform, string text, Voice voice, string replyTo = null)
        {
            if (voice != Voice.Tool && Muted) return;
            // A YouTube message to answer shows the broadcast is on, even if its start was missed.
            if (platform == Platform.Twitch ? !bot.Twitch.Ready : !bot.Live.OnYouTube && replyTo == null) return;
            text = Shorten(OneLine(text), platform == Platform.Twitch ? TwitchLength : YouTubeLength);
            if (text.Length == 0 || Wording.StartsCommand(text) || waiting.Count >= MaxWaiting) return;
            waiting.Enqueue(new Line { Platform = platform, Text = text, ReplyTo = replyTo, Voice = voice });
            SendNext();
        }

        void SendNext()
        {
            if (sending || waiting.Count == 0) return;
            DateTime now = DateTime.UtcNow;
            while (sent.Count > 0 && now - sent.Peek() > Window) sent.Dequeue();
            if (sent.Count >= Limit)
            {
                sending = true;
                bot.Loop.At(sent.Peek() + Window, () => { sending = false; SendNext(); });
                return;
            }

            Line line = waiting.Dequeue();
            if (line.Voice != Voice.Tool && Muted) { SendNext(); return; }
            bool twitch = line.Platform == Platform.Twitch;
            (string Text, DateTime Utc) last = twitch ? lastTwitch : lastYouTube;
            // Twitch drops a line that repeats the one before it within 30 seconds.
            if (line.ReplyTo == null && line.Text == last.Text && now - last.Utc < Window) { SendNext(); return; }
            if (twitch) lastTwitch = (line.Text, now); else lastYouTube = (line.Text, now);
            sent.Enqueue(now);
            sending = true;

            bool useBot = bot.Options.General.UseBotAccount;
            bot.Loop.Background(() =>
            {
                if (!twitch) bot.Cph.SendYouTubeMessageToLatestMonitored(line.Text, useBot, true);
                else if (line.ReplyTo != null) bot.Cph.TwitchReplyToMessage(line.Text, line.ReplyTo, useBot, true);
                else bot.Cph.SendMessage(line.Text, useBot, true);
                return true;
            }, _ => { sending = false; SendNext(); }, e =>
            {
                bot.Log.Error("Chat line not sent", e);
                sending = false;
                SendNext();
            });
        }

        static string OneLine(string text) => text.Replace('\r', ' ').Replace('\n', ' ').Trim();

        static string Shorten(string text, int max)
        {
            if (text.Length <= max) return text;
            int cut = text.LastIndexOf(' ', max - 1);
            if (cut < max / 2) cut = max - 1;
            if (char.IsHighSurrogate(text[cut - 1])) cut--;
            return text.Substring(0, cut) + "…";
        }
    }
}
