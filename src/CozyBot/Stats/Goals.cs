using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    public enum GoalScope { Stream, Month, Total }

    public sealed class Goal
    {
        public int Id { get; set; }
        public string Metric { get; set; }
        public double Target { get; set; }
        public GoalScope Scope { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime? EndUtc { get; set; }
    }

    // Running totals count every finished stream she hasn't left out, short ones included. The rest use comparable streams.
    sealed class GoalProgress
    {
        public Goal Goal;
        public string Label;
        public Unit Unit;
        public double? Value;
        public double Share;
        public bool Reached;
        public int Streams;
        public int StreamsReached;
        public DateTime? ReachedUtc;
        public string Text;

        public static GoalProgress Make(Goal goal, IEnumerable<PastStream> past, Choices choices)
        {
            Metric metric = Metric.Find(goal.Metric);
            bool perStream = goal.Scope == GoalScope.Stream;
            var all = past.Where(p => !p.Record.Exclude && (p.Comparable || metric.Adds && !perStream)
                && p.Record.StartUtc >= goal.StartUtc && p.Record.StartUtc < (goal.EndUtc ?? DateTime.MaxValue)).ToList();
            // A goal that has ended keeps showing its last month.
            DateTime month = MonthOf(goal.EndUtc < DateTime.UtcNow ? goal.EndUtc.Value : DateTime.UtcNow);
            var streams = goal.Scope == GoalScope.Month ? all.Where(p => MonthOf(p.Record.StartUtc) == month).ToList() : all;
            var values = Comparison.Values(streams, metric, choices.RaidAdjusted);
            var progress = new GoalProgress { Goal = goal, Label = metric.Label, Unit = metric.Unit, Streams = values.Count };
            progress.Value = perStream ? values.Cast<double?>().LastOrDefault() : Total(metric, values);
            progress.StreamsReached = values.Count(v => v >= goal.Target);
            progress.Reached = progress.Value >= goal.Target;
            progress.Share = Math.Max(0, Math.Min(1, (progress.Value ?? 0) / goal.Target));
            progress.ReachedUtc = FirstReached(goal, metric, all, choices.RaidAdjusted);
            progress.Text = progress.Say(metric, month, perStream ? WhenMeasured(streams, metric, choices.RaidAdjusted) : null);
            return progress;
        }

        static double? Total(Metric metric, List<double> values) => metric.Adds ? values.Sum() : Numbers.Median(values);

        static DateTime MonthOf(DateTime utc)
        {
            DateTime local = utc.ToLocalTime();
            return new DateTime(local.Year, local.Month, 1);
        }

        // The end of the stream that first got there, in any month.
        static DateTime? FirstReached(Goal goal, Metric metric, List<PastStream> streams, bool raidAdjusted)
        {
            var values = new List<double>();
            DateTime month = default;
            foreach (PastStream stream in streams)
            {
                if (metric.Of(stream, raidAdjusted) is not double value) continue;
                DateTime its = MonthOf(stream.Record.StartUtc);
                if (goal.Scope == GoalScope.Stream || goal.Scope == GoalScope.Month && its != month) values.Clear();
                month = its;
                values.Add(value);
                if (Total(metric, values) >= goal.Target) return stream.Record.EndUtc;
            }
            return null;
        }

        // The newest stream can be without this number, for example when it had no ads.
        static string WhenMeasured(List<PastStream> streams, Metric metric, bool raidAdjusted)
        {
            PastStream measured = streams.FindLast(p => metric.Of(p, raidAdjusted) != null);
            return measured == null || measured == streams[streams.Count - 1] ? "last stream" : "on " + Dates.Day(measured.Record.StartUtc);
        }

        string Say(Metric metric, DateTime month, string when)
        {
            string before = Reached || ReachedUtc is not DateTime first ? "" : $". First reached on {Dates.Day(first)}";
            if (Value is not double value) return "No streams counted yet" + before;
            string streams = Words.Count(Streams, "stream");
            string amounts = $"{metric.Show(value)} of {metric.Show(Goal.Target)}";
            string during = month == MonthOf(DateTime.UtcNow) ? "this month" : "in " + Dates.Month(month);
            return Goal.Scope switch
            {
                GoalScope.Stream => $"{amounts} {when}. Reached in {StreamsReached} of {streams}",
                GoalScope.Month => $"{amounts} {during} ({(metric.Adds ? "" : "typical of ")}{streams}){before}",
                _ => $"{amounts} so far ({(metric.Adds ? "" : "typical of ")}{streams}){before}"
            };
        }
    }
}
