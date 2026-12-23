using System;
using System.Collections.Generic;

namespace CozyBot
{
    public sealed class Welcomes : Module
    {
        static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
        readonly Queue<DateTime> sent = new();

        public Welcomes(Bot bot) : base(bot) { }

        public override void Start() => Bot.Heard += Greet;

        void Greet(ChatMessage message)
        {
            if (message.Platform != Platform.Twitch || message.Is(Roles.Streamer)) return;
            Viewer viewer = Bot.Viewers.Find(message.ViewerKey);
            if (viewer == null || viewer.OptOut || viewer.NoWelcome) return;

            int stream = Bot.Live.StreamId;
            bool firstToday = stream > 0 && viewer.WelcomedStreamId != stream;
            if (firstToday)
            {
                viewer.WelcomedStreamId = stream;
                Bot.Viewers.Changed(viewer);
            }
            if (message.IsFirstEver) Welcome(Options.Welcomes.FirstTime, "welcomeFirst", viewer);
            else if (firstToday && IsRegularToday(viewer)) Welcome(Options.Welcomes.Regulars, "welcomeRegular", viewer);
        }

        // This stream counts for them only when it ends, but they are here now.
        bool IsRegularToday(Viewer viewer) =>
            viewer.Streams + (viewer.LastStreamId == Bot.Live.StreamId ? 0 : 1) >= Options.General.RegularStreams;

        void Welcome(bool on, string key, Viewer viewer)
        {
            if (!on || Chat.Muted || !Bot.Twitch.Ready) return;
            DateTime now = DateTime.UtcNow;
            while (sent.Count > 0 && now - sent.Peek() > Window) sent.Dequeue();
            if (sent.Count >= Options.Welcomes.MaxPerFiveMinutes) return;
            if (Chat.Say(key, Voice.Automatic, Words.About(viewer))) sent.Enqueue(now);
        }
    }
}
