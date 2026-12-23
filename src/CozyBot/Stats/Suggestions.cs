using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    sealed class Suggestion
    {
        public string Id;
        public string Text;
        public string Metric;
        public string By;
        public string Group;
        public double Strength;
        public List<int> StreamIds;
        public List<int> OtherStreamIds;
    }

    // Sentences about differences that already happened. Never a prediction.
    sealed class Suggestions
    {
        public const int MinStreams = 8;
        const double MinDifference = 0.15;
        const int Shown = 3;

        public int Streams;
        public Locked Locked;
        public string Note;
        public List<Suggestion> Items;

        public static Suggestions Make(IEnumerable<PastStream> past, Choices choices, ICollection<string> dismissed)
        {
            List<PastStream> streams = Comparison.Comparable(past, choices);
            var found = new List<Suggestion>();
            int closest = 0;
            foreach (Grouping by in Grouping.All)
                foreach (KeyValuePair<string, List<PastStream>> group in by.Split(streams))
                {
                    var inside = new HashSet<PastStream>(group.Value);
                    var others = streams.Where(s => !inside.Contains(s)).ToList();
                    closest = Math.Max(closest, Math.Min(group.Value.Count, others.Count));
                    if (group.Value.Count < MinStreams || others.Count < MinStreams) continue;
                    foreach (Metric metric in Metric.All)
                        if (metric.Sentence != null && Check(metric, by, group.Key, group.Value, others, choices) is Suggestion suggestion)
                            found.Add(suggestion);
                }

            Locked locked = Locked.Until(closest, MinStreams);
            var items = OnePerComparison(found).Where(s => !dismissed.Contains(s.Id)).OrderByDescending(s => s.Strength).Take(Shown).ToList();
            return new Suggestions
            {
                Streams = streams.Count,
                Locked = locked,
                Items = items,
                Note = locked == null && items.Count == 0 ? $"Nothing to suggest right now ({Words.Count(streams.Count, "stream")})." : null
            };
        }

        static Suggestion Check(Metric metric, Grouping by, string group, List<PastStream> inside, List<PastStream> others, Choices choices)
        {
            var a = Measured(inside, metric, choices.RaidAdjusted);
            var b = Measured(others, metric, choices.RaidAdjusted);
            if (a.Count < MinStreams || b.Count < MinStreams) return null;
            var here = new Spread(a.Select(v => v.Value));
            var there = new Spread(b.Select(v => v.Value));
            double strength = Math.Abs(here.Typical - there.Typical) / Math.Max(here.Typical, there.Typical);
            if (!here.ClearOf(there) || strength < MinDifference || !HoldsInBothHalves(a, b, here.Typical > there.Typical)) return null;
            string amount = metric.Show(here.Typical);
            string numbers = string.Format(metric.Sentence, amount, metric.ShowShort(there.Typical), amount == "1" ? "" : "s");
            return new Suggestion
            {
                Id = $"{metric.Key}|{by.Key}|{group}",
                Text = $"{by.Describe(group, choices.Clock24)} {numbers} your other streams ({a.Count} and {b.Count} streams).",
                Metric = metric.Key,
                By = by.Key,
                Group = by.NameOf(group, choices.Clock24),
                Strength = here.Typical > there.Typical ? strength : -strength,
                StreamIds = a.Select(v => v.Stream.Record.Id).ToList(),
                OtherStreamIds = b.Select(v => v.Stream.Record.Id).ToList()
            };
        }

        static List<(PastStream Stream, double Value)> Measured(List<PastStream> streams, Metric metric, bool raidAdjusted)
        {
            var measured = new List<(PastStream, double)>();
            foreach (PastStream stream in streams)
                if (metric.Of(stream, raidAdjusted) is double value) measured.Add((stream, value));
            return measured;
        }

        // One good month can't create a suggestion.
        static bool HoldsInBothHalves(List<(PastStream Stream, double Value)> a, List<(PastStream Stream, double Value)> b, bool higher)
        {
            var starts = a.Concat(b).Select(v => v.Stream.Record.StartUtc).OrderBy(t => t).ToList();
            DateTime middle = starts[starts.Count / 2];
            return Holds(a, b, higher, t => t < middle) && Holds(a, b, higher, t => t >= middle);
        }

        static bool Holds(List<(PastStream Stream, double Value)> a, List<(PastStream Stream, double Value)> b, bool higher, Func<DateTime, bool> inHalf)
        {
            double? here = Numbers.Median(a.Where(v => inHalf(v.Stream.Record.StartUtc)).Select(v => v.Value));
            double? there = Numbers.Median(b.Where(v => inHalf(v.Stream.Record.StartUtc)).Select(v => v.Value));
            return higher ? here > there : here < there;
        }

        // With two groups each difference turns up twice, once from each side. The higher side is the one said.
        static IEnumerable<Suggestion> OnePerComparison(List<Suggestion> found) =>
            found.GroupBy(s => (s.Metric, s.By, Split(s))).Select(same =>
            {
                Suggestion best = same.OrderByDescending(s => Math.Abs(s.Strength)).ThenByDescending(s => s.Strength).First();
                best.Strength = Math.Abs(best.Strength);
                return best;
            });

        // The same text from either side.
        static string Split(Suggestion s) => string.Join(",", s.StreamIds[0] < s.OtherStreamIds[0] ? s.StreamIds : s.OtherStreamIds);
    }
}
