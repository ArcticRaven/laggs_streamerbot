using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    public sealed class Experiment
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Metric { get; set; }
        public string Change { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime? EndUtc { get; set; }

        // Empty compares all her streams.
        public string CompareType { get; set; }
        public string Note { get; set; }
    }

    sealed class ExperimentResult
    {
        const int MostBefore = 8;
        const int MinStreams = 5;

        public Experiment Experiment;
        public string Label;
        public Unit Unit;
        public Spread Before;
        public Spread After;
        public int StreamsBefore;
        public int StreamsAfter;
        public List<int> BeforeIds;
        public List<int> AfterIds;
        public Locked Locked;
        public string Verdict;
        public string Text;

        public static ExperimentResult Make(Experiment experiment, IEnumerable<PastStream> past, Choices choices)
        {
            Metric metric = Metric.Find(experiment.Metric);
            var streams = past.Where(p => (string.IsNullOrEmpty(experiment.CompareType) || p.Record.Type == experiment.CompareType)
                && metric.Of(p, choices.RaidAdjusted) != null).ToList();
            var before = Comparison.Comparable(streams, experiment.StartUtc.AddDays(-choices.Days), experiment.StartUtc);
            before = before.Skip(Math.Max(0, before.Count - MostBefore)).ToList();
            var after = Comparison.Comparable(streams, experiment.StartUtc, experiment.EndUtc ?? DateTime.MaxValue);
            var result = new ExperimentResult
            {
                Experiment = experiment,
                Label = metric.Label,
                Unit = metric.Unit,
                StreamsBefore = before.Count,
                StreamsAfter = after.Count,
                BeforeIds = before.Select(s => s.Record.Id).ToList(),
                AfterIds = after.Select(s => s.Record.Id).ToList(),
                Locked = Locked.Until(before.Count, MinStreams, "not enough streams from before the change")
                    ?? Locked.Until(after.Count, MinStreams, "can’t tell yet")
            };
            if (result.Locked == null) result.Judge(metric, before, after, choices.RaidAdjusted);
            return result;
        }

        void Judge(Metric metric, List<PastStream> before, List<PastStream> after, bool raidAdjusted)
        {
            Before = new Spread(Comparison.Values(before, metric, raidAdjusted));
            After = new Spread(Comparison.Values(after, metric, raidAdjusted));
            Verdict = Comparison.Verdict(After.ClearOf(Before));
            Text = $"{metric.Label}: a typical {metric.Show(After.Typical)} since the change, against {metric.ShowShort(Before.Typical)} before it " +
                $"({After.Count} and {Before.Count} streams).";
        }
    }
}
