using System;
using System.Collections.Generic;

namespace CozyBot
{
    // Numbers that a raid can bend, kept once for the whole stream and once without the raid.
    public sealed class RaidSensitive
    {
        public double? TypicalViewers { get; set; }
        public int? PeakViewers { get; set; }
        public int? PeakMinute { get; set; }
        public double? CameBack { get; set; }
        public double? NewViewerReturn { get; set; }
    }

    public sealed class RaidFigures
    {
        public int Minute { get; set; }
        public int Size { get; set; }
        public int Arrivals { get; set; }
        public double? Stayed { get; set; }
        public double? CameBack { get; set; }
    }

    public sealed class AdFigures
    {
        public int Minute { get; set; }
        public int Seconds { get; set; }
        public double? Change { get; set; }
    }

    public sealed class Moment
    {
        public string Kind { get; set; }
        public int Minute { get; set; }
        public double Change { get; set; }
    }

    // Everything worked out for one finished stream. Holds counts only, never who, so !forgetme has nothing to clear here.
    public sealed class StreamFigures
    {
        public int Id { get; set; }
        public int Version { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime? EndUtc { get; set; }
        public int AttendMinutes { get; set; }

        // The streams after this one that the return rates were checked against.
        public List<int> Next { get; set; } = new();

        public RaidSensitive Whole { get; set; } = new();
        public RaidSensitive BeforeRaid { get; set; }
        public int Known { get; set; }
        public int FirstTime { get; set; }
        public int Chatters { get; set; }
        public int Messages { get; set; }
        public double? MessagesPerMinute { get; set; }
        public double? MinutesInChat { get; set; }
        public double? Stay5 { get; set; }
        public double? Stay15 { get; set; }
        public double? Stay30 { get; set; }
        public double? Stay60 { get; set; }
        public int Follows { get; set; }
        public int? FollowerChange { get; set; }
        public double? FollowersReturn { get; set; }
        public int Subs { get; set; }
        public int Resubs { get; set; }
        public int GiftSubs { get; set; }
        public int Bits { get; set; }
        public List<RaidFigures> Raids { get; set; } = new();
        public List<AdFigures> Ads { get; set; } = new();
        public List<Moment> Moments { get; set; } = new();

        public RaidSensitive Viewers(bool raidAdjusted) => raidAdjusted && BeforeRaid != null ? BeforeRaid : Whole;
    }
}
