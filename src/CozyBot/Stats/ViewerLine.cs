using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    // Twitch's viewer count for each minute of a stream. Minutes the bot missed are empty.
    sealed class ViewerLine
    {
        readonly int?[] minutes;

        public ViewerLine(IReadOnlyList<Sample> samples)
        {
            minutes = new int?[samples.Count == 0 ? 0 : samples.Max(s => s.Minute) + 1];
            foreach (Sample sample in samples) minutes[sample.Minute] = sample.Viewers;
        }

        public int Length => minutes.Length;
        public int? At(int minute) => minutes[minute];

        // From is included, to is not.
        public IEnumerable<double> Between(int from, int to)
        {
            to = Math.Min(to, minutes.Length);
            for (int i = Math.Max(from, 0); i < to; i++)
                if (minutes[i] is int viewers) yield return viewers;
        }

        public double? Typical(int from, int to) => Numbers.Median(Between(from, to));

        public double? Change(int minute, int before, int resume, int after) =>
            Typical(resume, resume + after) - Typical(minute - before, minute);
    }
}
