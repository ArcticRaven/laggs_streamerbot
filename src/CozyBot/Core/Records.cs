using System;
using System.Collections.Generic;
using LiteDB;

namespace CozyBot
{
    // One row per person, kept for life. Clearing old stream detail never changes these totals.
    public sealed class Viewer
    {
        [BsonId] public string Key { get; set; }
        public string Login { get; set; }
        public string Name { get; set; }
        public DateTime FirstSeenUtc { get; set; }
        public DateTime? FirstChatUtc { get; set; }
        public DateTime LastSeenUtc { get; set; }
        public int Streams { get; set; }
        public int Minutes { get; set; }
        public int Messages { get; set; }
        public int FocusSessions { get; set; }
        public int RaidsBrought { get; set; }
        public int Streak { get; set; }
        public int LongestStreak { get; set; }
        public int LastStreamId { get; set; }
        public DateTime? FollowedUtc { get; set; }
        public int Bits { get; set; }
        public int GiftsGiven { get; set; }
        public int SubMonths { get; set; }
        public Roles Roles { get; set; }
        public int WelcomedStreamId { get; set; }
        public bool OptOut { get; set; }
        public DateTime? OptOutUtc { get; set; }
        public bool Excluded { get; set; }
        public bool NoWelcome { get; set; }
        public int Removed { get; set; }
        public int Timeouts { get; set; }
        public int Warnings { get; set; }
        public int Bans { get; set; }

        public static string KeyFor(Platform platform, string userId) =>
            (platform == Platform.YouTube ? "yt:" : "tw:") + userId;

        [BsonIgnore] public string UserId => Key.Substring(3);
        [BsonIgnore] public Platform Platform => Key.StartsWith("yt:", StringComparison.Ordinal) ? Platform.YouTube : Platform.Twitch;
        [BsonIgnore] public bool Counted => !OptOut && !Excluded;
        [BsonIgnore] public bool HasModRecord => Removed + Timeouts + Warnings + Bans > 0;
    }

    public sealed class Segment
    {
        public DateTime StartUtc { get; set; }
        public DateTime? EndUtc { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public string CategoryId { get; set; }
        public List<string> Tags { get; set; } = new();
        public string Type { get; set; }
    }

    public sealed class StreamTotals
    {
        public double MedianViewers { get; set; }
        public double AverageViewers { get; set; }
        public int PeakViewers { get; set; }
        public int PeakMinute { get; set; }
        public int Known { get; set; }
        public int FirstTime { get; set; }
        public int Returning { get; set; }
        public int Chatters { get; set; }
        public int Messages { get; set; }
        public int Follows { get; set; }
        public int Subs { get; set; }
        public int Resubs { get; set; }
        public int GiftSubs { get; set; }
        public int Bits { get; set; }
        public int Raids { get; set; }
        public int RaidViewers { get; set; }
        public int AdBreaks { get; set; }
        public int AdSeconds { get; set; }
        public int WatchMinutes { get; set; }
        public int FocusRounds { get; set; }
        public int ModActions { get; set; }
    }

    public sealed class StreamRecord
    {
        public int Id { get; set; }
        public string TwitchId { get; set; }
        public string YouTubeId { get; set; }
        public bool OnTwitch { get; set; }
        public bool OnYouTube { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime? EndUtc { get; set; }
        public string LocalDate { get; set; }
        public DayOfWeek Weekday { get; set; }
        public int LocalStartMinute { get; set; }
        public int LengthMinutes { get; set; }
        public string Type { get; set; }
        public List<Segment> Segments { get; set; } = new();
        public int? FollowersStart { get; set; }
        public int? FollowersEnd { get; set; }
        public bool Complete { get; set; }
        public int GapMinutes { get; set; }
        public int SharedChatMinutes { get; set; }
        public bool Exclude { get; set; }
        public string Note { get; set; } = "";
        public StreamTotals Totals { get; set; }
    }

    public sealed class Sample
    {
        public int Id { get; set; }
        public int StreamId { get; set; }
        public int Minute { get; set; }
        public int? Viewers { get; set; }
        public int? ChatList { get; set; }
        public int Messages { get; set; }
        public int Chatters { get; set; }
        public int? YouTubeViewers { get; set; }
    }

    public sealed class Attendance
    {
        [BsonId] public string Id { get; set; }
        public int StreamId { get; set; }
        public string Viewer { get; set; }
        public int FirstMinute { get; set; }
        public int LastMinute { get; set; }
        public int Minutes { get; set; }
        public int Messages { get; set; }
        public Dictionary<string, int> Emotes { get; set; } = new();
        public bool FirstEver { get; set; }
        public bool AfterRaid { get; set; }
        public bool Followed { get; set; }
        public int Bits { get; set; }
        public int GiftsGiven { get; set; }
        public string Sub { get; set; }
        public int Focus { get; set; }

        public static string IdFor(int streamId, string viewer) => streamId + "/" + viewer;
    }

    // Kinds: follow sub resub gift giftbomb cheer raid_in raid_out watch_streak hype_start hype_end ad title
    // category tags mode scene focus_work focus_break focus_end poll redeem shoutout marker clip muted unmuted
    // restart gap member superchat emergency_stop shared_chat
    public sealed class StreamEvent
    {
        public int Id { get; set; }
        public int StreamId { get; set; }
        public DateTime Utc { get; set; }
        public int Minute { get; set; }
        public string Kind { get; set; }
        public string Viewer { get; set; }
        public int Amount { get; set; }
        public string Detail { get; set; }
    }

    public sealed class ModEntry
    {
        public int Id { get; set; }
        public DateTime Utc { get; set; }
        public int StreamId { get; set; }
        public string Viewer { get; set; }
        public string Login { get; set; }
        public string Filter { get; set; }
        public int ListId { get; set; }
        public string Term { get; set; }
        public string Action { get; set; }
        public string Text { get; set; }
        public bool Fine { get; set; }
    }

    // Kind: note timeout untimeout warning ban unban
    public sealed class ModNote
    {
        public int Id { get; set; }
        public DateTime Utc { get; set; }
        public string Viewer { get; set; }
        public string Login { get; set; }
        public string Kind { get; set; }
        public string By { get; set; }
        public string Text { get; set; }
        public int Seconds { get; set; }
    }
}
