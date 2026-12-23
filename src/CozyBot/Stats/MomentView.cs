using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    sealed class MomentKind
    {
        public string Kind;
        public string Label;
        public int Moments;
        public int Streams;
        public Spread Change;
        public string Text;
        public Locked Locked;
        public List<object> Items;
    }

    // What viewers did in the 10 minutes after each kind of event, across streams.
    static class MomentView
    {
        const int MinMoments = 5;
        const int ItemsShown = 50;

        public static List<MomentKind> Make(IEnumerable<PastStream> past, Choices choices) =>
            Comparison.Comparable(past, choices)
                .SelectMany(s => s.Figures.Moments.Where(m => !choices.RaidAdjusted || !BentByRaid(s.Figures, m)).Select(m => (Stream: s, Moment: m)))
                .GroupBy(m => m.Moment.Kind)
                .Select(g => Kind(g.Key, g.ToList()))
                .OrderByDescending(k => k.Moments).ToList();

        // A raid that arrives in the minutes being compared would be credited to the other event.
        static bool BentByRaid(StreamFigures figures, Moment moment) =>
            figures.BeforeRaid != null && moment.Kind != "raid_in" && figures.Raids.Any(r =>
                r.Size >= FigureMaker.RaidSize && r.Minute >= moment.Minute - FigureMaker.MomentBefore && r.Minute <= moment.Minute + FigureMaker.MomentAfter);

        static MomentKind Kind(string kind, List<(PastStream Stream, Moment Moment)> moments)
        {
            int streams = moments.Select(m => m.Stream.Record.Id).Distinct().Count();
            Locked locked = Locked.Until(moments.Count, MinMoments, "not enough moments yet");
            Spread change = locked == null ? new Spread(moments.Select(m => m.Moment.Change)) : null;
            return new MomentKind
            {
                Kind = kind,
                Label = Markers.NameOf(kind),
                Moments = moments.Count,
                Streams = streams,
                Locked = locked,
                Change = change,
                Text = change == null ? null : Say(change.Typical, moments.Count, streams),
                Items = moments.OrderByDescending(m => m.Stream.Record.StartUtc).Take(ItemsShown).Select(m => (object)new { m.Stream.Record.Id, Date = m.Stream.Record.LocalDate, m.Moment.Minute, m.Moment.Change }).ToList()
            };
        }

        static string Say(double change, int moments, int streams)
        {
            string from = $"({Words.Count(moments, "time")} in {Words.Count(streams, "stream")})";
            string amount = Metric.ShowCount(System.Math.Abs(change));
            if (amount == "0") return "No typical change in viewers over the next 10 minutes " + from + ".";
            return $"A typical {amount} {(change > 0 ? "more" : "fewer")} viewer{(amount == "1" ? "" : "s")} over the next 10 minutes {from}.";
        }
    }
}
