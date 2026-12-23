using System;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // The status lights on Home. Nothing is polled: Streamer.bot's events change them,
    // and opening the panel asks once more for what has no event.
    sealed class Connections
    {
        static readonly TimeSpan AskAgain = TimeSpan.FromSeconds(20);

        readonly Bot bot;
        bool obs;
        bool youTube;
        bool twitchDropped;
        DateTime askedUtc;

        public Connections(Bot bot) => this.bot = bot;

        // Core subscribes before the modules start, so it has read the accounts again by the time these run.
        public void Start()
        {
            bot.On(EventType.TwitchBroadcasterAuthenticated, e => Push());
            bot.On(EventType.TwitchBotEventSubConnected, e => Push());
            bot.On(EventType.ObsConnected, e => Change(() => obs = true));
            bot.On(EventType.ObsDisconnected, e => Change(() => obs = false));
            bot.On(EventType.TwitchBroadcasterEventSubConnected, e => Change(() => twitchDropped = false));
            bot.On(EventType.TwitchBroadcasterEventSubDisconnected, e => Change(() => twitchDropped = true));
        }

        public void Ask()
        {
            if (DateTime.UtcNow - askedUtc < AskAgain) return;
            askedUtc = DateTime.UtcNow;
            bot.Loop.Background(() => (Obs: bot.Cph.ObsIsConnected(), YouTube: !string.IsNullOrEmpty(bot.People.YouTubeOwner()?.UserId)), now =>
            {
                if (now.Obs != obs || now.YouTube != youTube) Change(() => (obs, youTube) = (now.Obs, now.YouTube));
            });
        }

        void Change(Action change)
        {
            change();
            Push();
        }

        void Push() => bot.Web.Push("lights", State());

        public object State() => new
        {
            twitch = Twitch(),
            botAccount = bot.Twitch.BotAccount != null
                ? Light("good", "Chats as " + bot.Twitch.BotAccount.Name + ".")
                : Light("warn", "No bot account, so the bot chats as you. Add one in Streamer.bot under Platforms, Twitch, Accounts."),
            youTube = youTube
                ? Light("good", "YouTube is connected.")
                : Light("off", "YouTube isn’t connected. Connect it in Streamer.bot if you stream there."),
            obs = obs
                ? Light("good", "OBS is connected.")
                : Light("warn", "OBS isn’t connected. Turn on its WebSocket server and add it in Streamer.bot under Stream Apps."),
            database = bot.Store.LoadProblem == null
                ? Light("good", "The database is open.")
                : Light("warn", bot.Store.LoadProblem)
        };

        object Twitch()
        {
            if (!bot.Twitch.Ready) return Light("bad", "Twitch isn’t connected. Sign in to it in Streamer.bot under Platforms, Twitch, Accounts.");
            return twitchDropped
                ? Light("warn", "Streamer.bot lost its connection to Twitch and is trying again.")
                : Light("good", "Connected as " + bot.Twitch.Broadcaster.Name + ".");
        }

        static object Light(string state, string text) => new { state, text };
    }
}
