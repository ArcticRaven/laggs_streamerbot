using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    static class Numbers
    {
        public static double? Median(IEnumerable<double> values)
        {
            double[] sorted = Sorted(values);
            return sorted.Length == 0 ? null : Percentile(sorted, 0.5);
        }

        public static double[] Sorted(IEnumerable<double> values)
        {
            double[] sorted = values.ToArray();
            Array.Sort(sorted);
            return sorted;
        }

        public static double Percentile(double[] sorted, double share)
        {
            double place = share * (sorted.Length - 1);
            int below = (int)place;
            if (below == sorted.Length - 1) return sorted[below];
            return sorted[below] + (place - below) * (sorted[below + 1] - sorted[below]);
        }

        public static double? Share(int part, int whole) => whole == 0 ? null : (double)part / whole;
    }

    // Where a set of streams sits: the typical value, the usual range (the middle half) and the extremes.
    sealed class Spread
    {
        public int Count { get; }
        public double Typical { get; }
        public double Lowest { get; }
        public double Highest { get; }
        public double UsualFrom { get; }
        public double UsualTo { get; }

        // Needs at least one value.
        public Spread(IEnumerable<double> values)
        {
            double[] sorted = Numbers.Sorted(values);
            Count = sorted.Length;
            Typical = Numbers.Percentile(sorted, 0.5);
            UsualFrom = Numbers.Percentile(sorted, 0.25);
            UsualTo = Numbers.Percentile(sorted, 0.75);
            Lowest = sorted[0];
            Highest = sorted[sorted.Length - 1];
        }

        public bool ClearOf(Spread other) => UsualFrom > other.UsualTo || UsualTo < other.UsualFrom;
    }

    // Sent instead of a result until there is enough to base one on.
    sealed class Locked
    {
        public int Have { get; private set; }
        public int Need { get; private set; }
        public string Text { get; private set; }

        public static Locked Until(int have, int need, string text = "not enough streams yet") =>
            have >= need ? null : new Locked { Have = have, Need = need, Text = $"{text} ({have} of {need})" };

        public static Locked Because(string text) => new() { Text = text };
    }
}
