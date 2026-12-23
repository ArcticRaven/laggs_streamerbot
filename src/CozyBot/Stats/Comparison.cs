using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    sealed class ComparedGroup
    {
        public string Name;
        public int Streams;
        public Spread Spread;
        public Locked Locked;
        public List<int> StreamIds;
    }

    sealed class ComparedPair
    {
        public string A;
        public string B;
        public bool Clear;
        public string Verdict;
        public string Text;
    }

    // Groups of streams side by side for one number.
    sealed class Comparison
    {
        public const int MinStreams = 5;

        public string Metric;
        public string Label;
        public Unit Unit;
        public string By;
        public bool RaidAdjusted;
        public int Streams;
        public Locked Locked;
        public List<ComparedGroup> Groups;
        public List<ComparedPair> Pairs;

        // Complete, long enough, not left out, and inside the range.
        public static List<PastStream> Comparable(IEnumerable<PastStream> past, DateTime fromUtc, DateTime toUtc) =>
            past.Where(p => p.Comparable && p.Record.StartUtc >= fromUtc && p.Record.StartUtc < toUtc).ToList();

        public static List<PastStream> Comparable(IEnumerable<PastStream> past, Choices choices) =>
            Comparable(past, DateTime.UtcNow.AddDays(-choices.Days), DateTime.MaxValue);

        public static List<double> Values(IEnumerable<PastStream> streams, Metric metric, bool raidAdjusted) =>
            streams.Select(s => metric.Of(s, raidAdjusted)).Where(v => v != null).Select(v => v.Value).ToList();

        public static Comparison Make(IEnumerable<PastStream> past, Metric metric, Grouping by, Choices choices)
        {
            var measured = Comparable(past, choices).Where(s => metric.Of(s, choices.RaidAdjusted) != null).ToList();
            var groups = by.Split(measured)
                .Select(g => Group(by.NameOf(g.Key, choices.Clock24), g.Value, metric, choices.RaidAdjusted))
                .OrderByDescending(g => g.Streams).ToList();
            var ready = groups.Where(g => g.Locked == null).ToList();
            return new Comparison
            {
                Metric = metric.Key,
                Label = metric.Label,
                Unit = metric.Unit,
                By = by.Key,
                RaidAdjusted = choices.RaidAdjusted,
                Streams = measured.Count,
                Groups = groups,
                Pairs = Pair(ready, metric),
                Locked = Locked.Until(groups.Count > 1 ? groups[1].Streams : 0, MinStreams)
            };
        }

        static ComparedGroup Group(string name, List<PastStream> streams, Metric metric, bool raidAdjusted)
        {
            Locked locked = Locked.Until(streams.Count, MinStreams);
            return new ComparedGroup
            {
                Name = name,
                Streams = streams.Count,
                Locked = locked,
                Spread = locked == null ? new Spread(Values(streams, metric, raidAdjusted)) : null,
                StreamIds = streams.Select(s => s.Record.Id).ToList()
            };
        }

        static List<ComparedPair> Pair(List<ComparedGroup> groups, Metric metric)
        {
            var pairs = new List<ComparedPair>();
            for (int i = 0; i < groups.Count; i++)
                for (int j = i + 1; j < groups.Count; j++)
                {
                    ComparedGroup a = groups[i], b = groups[j];
                    bool clear = a.Spread.ClearOf(b.Spread);
                    pairs.Add(new ComparedPair
                    {
                        A = a.Name,
                        B = b.Name,
                        Clear = clear,
                        Verdict = Verdict(clear),
                        Text = $"{a.Name}: typical {metric.Show(a.Spread.Typical)}. {b.Name}: typical {metric.Show(b.Spread.Typical)} ({a.Streams} and {b.Streams} streams)."
                    });
                }
            return pairs;
        }

        public static string Verdict(bool clear) => clear ? "clear difference" : "too close to call";
    }
}
