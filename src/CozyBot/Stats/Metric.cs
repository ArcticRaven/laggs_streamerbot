using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CozyBot
{
    enum Unit { Count, Minutes, Percent }

    // One number that a stream has. Every view picks from this list.
    sealed class Metric
    {
        public static readonly IReadOnlyList<Metric> All = new[]
        {
            new Metric("typicalViewers", "Typical viewers", Unit.Count, (f, raid) => f.Viewers(raid).TypicalViewers)
                { Sentence = "had a typical {0} viewer{2}, against {1} for" },
            new Metric("peakViewers", "Peak viewers", Unit.Count, (f, raid) => f.Viewers(raid).PeakViewers),
            new Metric("knownViewers", "Known viewers", Unit.Count, (f, _) => f.Known)
                { Sentence = "had a typical {0} known viewer{2}, against {1} for" },
            new Metric("firstTimeViewers", "First-time viewers", Unit.Count, (f, _) => f.FirstTime)
                { Adds = true, Sentence = "had a typical {0} first-time viewer{2}, against {1} for" },
            new Metric("returningViewers", "Returning viewers", Unit.Count, (f, _) => f.Known - f.FirstTime),
            new Metric("minutesInChat", "Time in chat list (estimate)", Unit.Minutes, (f, _) => f.MinutesInChat)
                { Sentence = "kept people a typical {0}, against {1} for" },
            new Metric("stay5", "Still here after 5 minutes", Unit.Percent, (f, _) => f.Stay5),
            new Metric("stay15", "Still here after 15 minutes", Unit.Percent, (f, _) => f.Stay15),
            new Metric("stay30", "Still here after 30 minutes", Unit.Percent, (f, _) => f.Stay30),
            new Metric("stay60", "Still here after 60 minutes", Unit.Percent, (f, _) => f.Stay60),
            new Metric("cameBack", "Came back within 3 streams", Unit.Percent, (f, raid) => f.Viewers(raid).CameBack)
                { LaterStreams = FigureMaker.CameBackStreams, Sentence = "had a typical {0} of people come back within 3 streams, against {1} for" },
            new Metric("newViewerReturn", "New viewers back within 5 streams", Unit.Percent, (f, raid) => f.Viewers(raid).NewViewerReturn)
                { LaterStreams = FigureMaker.ReturnStreams, Sentence = "had a typical {0} of new viewers come back within 5 streams, against {1} for" },
            new Metric("chatters", "Chatters", Unit.Count, (f, _) => f.Chatters),
            new Metric("messagesPerMinute", "Messages per minute", Unit.Count, (f, _) => f.MessagesPerMinute)
                { Sentence = "had a typical {0} message{2} a minute, against {1} for" },
            new Metric("chatShare", "Share of known viewers who chatted", Unit.Percent, (f, _) => Numbers.Share(f.Chatters, f.Known)),
            new Metric("follows", "Follows", Unit.Count, (f, _) => f.Follows)
                { Adds = true, Sentence = "had a typical {0} follow{2}, against {1} for" },
            new Metric("followerChange", "Change in follower total", Unit.Count, (f, _) => f.FollowerChange) { Adds = true },
            new Metric("followsPerNewViewer", "Follows per first-time viewer", Unit.Count, (f, _) => Numbers.Share(f.Follows, f.FirstTime)),
            new Metric("followersReturn", "Followers back within 5 streams", Unit.Percent, (f, _) => f.FollowersReturn)
                { LaterStreams = FigureMaker.ReturnStreams },
            new Metric("subs", "Subs", Unit.Count, (f, _) => f.Subs) { Adds = true, AfterEnd = true },
            new Metric("resubs", "Resubs", Unit.Count, (f, _) => f.Resubs) { Adds = true, AfterEnd = true },
            new Metric("giftSubs", "Gift subs", Unit.Count, (f, _) => f.GiftSubs) { Adds = true, AfterEnd = true },
            new Metric("bits", "Bits", Unit.Count, (f, _) => f.Bits) { Adds = true, AfterEnd = true },
            new Metric("raidArrivals", "Raid arrivals (estimate)", Unit.Count, (f, _) => f.Raids.Count == 0 ? null : f.Raids.Sum(r => r.Arrivals)) { Adds = true },
            new Metric("raidStay", "Raid arrivals here after 15 minutes (estimate)", Unit.Percent, (f, _) => Middle(f.Raids.Select(r => r.Stayed))),
            new Metric("raidReturn", "Raid arrivals back within 5 streams (estimate)", Unit.Percent, (f, _) => Middle(f.Raids.Select(r => r.CameBack))),
            new Metric("adDip", "Change after ads", Unit.Count, (f, _) => Middle(f.Ads.Select(a => a.Change)))
        };

        readonly Func<StreamFigures, bool, double?> value;

        Metric(string key, string label, Unit unit, Func<StreamFigures, bool, double?> value)
        {
            Key = key;
            Label = label;
            Unit = unit;
            this.value = value;
        }

        public string Key { get; }
        public string Label { get; }
        public Unit Unit { get; }

        // Later streams needed before the number exists.
        public int LaterStreams { get; private set; }

        // Can be added up over a month. Others only have a typical value.
        public bool Adds { get; private set; }

        // Counted by the recorder when the stream ends.
        public bool AfterEnd { get; private set; }

        // For suggestions. {2} is the plural s. Numbers without a sentence are never suggested on.
        public string Sentence { get; private set; }

        public double? Of(PastStream stream, bool raidAdjusted) => value(stream.Figures, raidAdjusted);

        public static Metric Find(string key) =>
            All.FirstOrDefault(m => m.Key == key) ?? throw new InvalidValueException("Pick one of the numbers in the list.");

        public string Show(double number) => Unit switch
        {
            Unit.Percent => Math.Round(number * 100).ToString("0", CultureInfo.InvariantCulture) + "%",
            Unit.Minutes => Words.Count((int)Math.Round(number), "minute"),
            _ => ShowCount(number)
        };

        // The unit isn't repeated in the second half of a sentence.
        public string ShowShort(double number) =>
            Unit == Unit.Minutes ? Math.Round(number).ToString("0", CultureInfo.InvariantCulture) : Show(number);

        public static string ShowCount(double number) =>
            number.ToString(Math.Abs(number) < 1 ? "0.##" : Math.Abs(number) < 10 ? "0.#" : "#,0", CultureInfo.InvariantCulture);

        static double? Middle(IEnumerable<double?> values) => Numbers.Median(values.Where(v => v != null).Select(v => v.Value));
    }
}
