using System.Linq;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // Thank-yous for YouTube support, and her Twitch title copied to the YouTube broadcast.
    public sealed class YouTube : Module
    {
        const int MaxTitle = 100;
        string mirrored;
        bool following;

        public YouTube(Bot bot) : base(bot) { }

        public override void Start()
        {
            Bot.On(EventType.YouTubeSuperChat, e => Thank(e, "youtubeSuperChat", "amount", Known(e, "amount")));
            Bot.On(EventType.YouTubeSuperSticker, e => Thank(e, "youtubeSuperSticker", "amount", Known(e, "amount")));
            Bot.On(EventType.YouTubeNewSponsor, e =>
                Thank(e, e.Flag("isUpgrade") ? "youtubeUpgrade" : "youtubeMember", "level", Known(e, "levelName")));
            Bot.On(EventType.YouTubeMemberMileStone, e =>
                Thank(e, "youtubeMilestone", "duration", Words.Count(e.Number("months"), "month"), "level", Known(e, "levelName")));
            Bot.On(EventType.YouTubeMembershipGift, e =>
                Thank(e, "youtubeGift", "memberships", Words.Count(e.Number("count"), "membership")));

            Bot.Live.InfoChanged += MirrorTitle;
            Bot.Live.Ended += () => Bot.SetNotice("youtubeTitle", null);
            Bot.On(EventType.YouTubeBroadcastStarted, _ => StartMirror());
            Bot.On(EventType.TwitchStreamOnline, _ => StartMirror());
            // The broadcast got its title before the restart.
            Bot.Live.YouTubeRestored += () => Follow(Fit(Bot.Live.Title));
        }

        // Null skips the variants that use it.
        static string Known(Event e, string name) => e.Text(name) is { Length: > 0 } text ? text : null;

        void Thank(Event e, string key, params string[] facts)
        {
            if (!Options.YouTube.Thank) return;
            Viewer viewer = Bot.Viewers.Find(Viewer.KeyFor(Platform.YouTube, e.Text("userId")));
            string[] person = { "user", Known(e, "user"), "login", Known(e, "userName") };
            Chat.SayOn(Platform.YouTube, key, Voice.Automatic, Words.About(viewer, person.Concat(facts).ToArray()));
        }

        // On YouTube alone, the title she gave the broadcast stays until she changes the Twitch one.
        void StartMirror()
        {
            Follow(Bot.Live.OnTwitch ? null : Fit(Bot.Live.Title));
            MirrorTitle();
        }

        void Follow(string from)
        {
            mirrored = from;
            following = true;
        }

        // InfoChanged also runs for category and tag changes.
        void MirrorTitle()
        {
            string title = Fit(Bot.Live.Title);
            if (!following || !Options.YouTube.MirrorTitle || !Bot.Live.OnYouTube || title.Length == 0 || title == mirrored) return;
            mirrored = title;
            Bot.Loop.Background(() => Bot.Cph.YouTubeSetTitle(title), took => Mirrored(took), e =>
            {
                Bot.Log.Error("The YouTube title wasn't changed", e);
                Mirrored(false);
            });
        }

        void Mirrored(bool took)
        {
            if (!took) mirrored = null;
            Bot.SetNotice("youtubeTitle", took ? null : "YouTube didn’t take the new title. You can change it in YouTube Studio.");
        }

        // YouTube allows 100 characters and no angle brackets; Twitch allows 140.
        static string Fit(string title)
        {
            title = title.Replace("<", "").Replace(">", "").Trim();
            if (title.Length <= MaxTitle) return title;
            int cut = char.IsHighSurrogate(title[MaxTitle - 2]) ? MaxTitle - 2 : MaxTitle - 1;
            return title.Substring(0, cut) + "…";
        }
    }
}
