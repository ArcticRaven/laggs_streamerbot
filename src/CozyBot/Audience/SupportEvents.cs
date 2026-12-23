using System;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // Writes each follow, sub, gift, cheer, raid and so on as an event row and onto the viewer.
    // Streamer.bot's test events get a row without a person, so nobody's lifetime numbers change.
    public sealed class SupportEvents
    {
        readonly Bot bot;
        readonly Attendees attendees;

        public SupportEvents(Bot bot, Attendees attendees)
        {
            this.bot = bot;
            this.attendees = attendees;
        }

        public void Start()
        {
            bot.On(EventType.TwitchFollow, Follow);
            bot.On(EventType.TwitchSub, e => Sub(e, "sub", 1, e.Text("tier")));
            bot.On(EventType.TwitchReSub, e => Sub(e, "resub", e.Number("cumulative", 1), e.Text("tier")));
            bot.On(EventType.TwitchPrimePaidUpgrade, e => Sub(e, "sub", 1, "upgrade"));
            bot.On(EventType.TwitchGiftPaidUpgrade, e => Sub(e, "sub", 1, "upgrade"));
            bot.On(EventType.TwitchGiftSub, Gift);
            bot.On(EventType.TwitchGiftBomb, e => Give(e, "giftbomb", e.Number("gifts"), e.Text("tier")));
            // The gift itself has its own event, so this one adds no sub.
            bot.On(EventType.TwitchPayItForward, e => bot.Live.Record("gift", Supporter(e)?.Key, 0, "pay it forward"));
            bot.On(EventType.TwitchCheer, Cheer);
            bot.On(EventType.TwitchRaid, Raid);
            bot.On(EventType.TwitchRaidSend, e => bot.Live.Record("raid_out", null, e.Number("viewers"), e.Text("raidUser")));
            bot.On(EventType.TwitchWatchStreak, e => bot.Live.Record("watch_streak", Supporter(e)?.Key, e.Number("watchStreak")));
            bot.On(EventType.TwitchHypeTrainStart, e => bot.Live.Record("hype_start", null, e.Number("level")));
            bot.On(EventType.TwitchHypeTrainEnd, e => bot.Live.Record("hype_end", null, e.Number("level")));
            bot.On(EventType.TwitchAdRun, e =>
                bot.Live.Record("ad", null, e.Number("adLength"), e.Flag("adScheduled") ? "scheduled" : "manual"));
            bot.On(EventType.TwitchPollCompleted, e => bot.Live.Record("poll", null, e.Number("poll.totalVotes"), e.Text("poll.Title")));
            bot.On(EventType.TwitchRewardRedemption, e =>
                bot.Live.Record("redeem", Supporter(e)?.Key, e.Number("rewardCost"), e.Text("rewardName")));

            bot.On(EventType.YouTubeSuperChat, e => YouTube(e, "superchat", 0, e.Text("amount")));
            bot.On(EventType.YouTubeSuperSticker, e => YouTube(e, "superchat", 0, e.Text("amount")));
            bot.On(EventType.YouTubeNewSponsor, e => YouTube(e, "member", 1, e.Text("levelName")));
            bot.On(EventType.YouTubeMemberMileStone, e => YouTube(e, "member", e.Number("months"), e.Text("levelName")));
            bot.On(EventType.YouTubeMembershipGift, e => YouTube(e, "member", e.Number("count"), "gifted"));
        }

        // Null when this event may not be tied to a person.
        Viewer Supporter(Event e, Platform platform = Platform.Twitch)
        {
            string id = e.Text("userId"), login = e.Text("userName", e.Text("user"));
            if (e.IsTest || id.Length == 0 || e.IsAnonymous || bot.People.IsIgnored(platform, id, login)) return null;
            if (platform == Platform.Twitch ? bot.Twitch.IsOwnAccount(id) : id == e.Text("broadcastUserId")) return null;
            Viewer viewer = bot.Viewers.See(Viewer.KeyFor(platform, id), login, e.Text("user", login));
            return viewer.Counted ? viewer : null;
        }

        void YouTube(Event e, string kind, int amount, string detail) =>
            bot.Live.Record(kind, Supporter(e, Platform.YouTube)?.Key, amount, detail);

        void Follow(Event e)
        {
            Viewer viewer = Supporter(e);
            bot.Live.Record("follow", viewer?.Key);
            if (viewer == null) return;
            viewer.FollowedUtc = e.Utc;
            if (attendees.Of(viewer) is Attendance row) row.Followed = true;
        }

        void Sub(Event e, string kind, int amount, string detail)
        {
            Viewer viewer = Supporter(e);
            bot.Live.Record(kind, viewer?.Key, amount, detail);
            if (viewer == null) return;
            viewer.SubMonths = Math.Max(viewer.SubMonths, Math.Max(amount, e.Number("monthsSubscribed")));
            if (attendees.Of(viewer) is Attendance row) row.Sub = kind;
        }

        // Gifts from a bomb arrive one by one after the bomb itself, which already has the count.
        void Gift(Event e)
        {
            if (!e.IsTest) attendees.SetSub(Viewer.KeyFor(Platform.Twitch, e.Text("recipientId")), "gifted");
            if (!e.Flag("fromGiftBomb")) Give(e, "gift", 1, e.Text("tier"));
        }

        void Give(Event e, string kind, int count, string tier)
        {
            Viewer viewer = Supporter(e);
            bot.Live.Record(kind, viewer?.Key, count, tier);
            if (viewer == null) return;
            viewer.GiftsGiven += count;
            if (attendees.Of(viewer) is Attendance row) row.GiftsGiven += count;
        }

        void Cheer(Event e)
        {
            if (e.Flag("fromSharedChat")) return;
            Viewer viewer = Supporter(e);
            int bits = e.Number("bits");
            bot.Live.Record("cheer", viewer?.Key, bits);
            if (viewer == null) return;
            viewer.Bits += bits;
            if (attendees.Of(viewer) is Attendance row) row.Bits += bits;
        }

        void Raid(Event e)
        {
            Viewer viewer = Supporter(e);
            bot.Live.Record("raid_in", viewer?.Key, e.Number("viewers"));
            attendees.Raided();
            if (viewer != null) viewer.RaidsBrought++;
        }
    }
}
