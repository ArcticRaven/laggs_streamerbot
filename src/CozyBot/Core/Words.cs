using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CozyBot
{
    public static class Words
    {
        // "3 years 2 months", "2 hours 5 minutes", "40 seconds": the two largest units.
        public static string Span(TimeSpan time)
        {
            if (time < TimeSpan.Zero) time = TimeSpan.Zero;
            if (time.TotalMinutes < 1) return Count((int)time.TotalSeconds, "second");
            return Join((time.Days, "day"), (time.Hours, "hour"), (time.Minutes, "minute"));
        }

        // Calendar years and months, for follow dates.
        public static string Since(DateTime fromUtc)
        {
            DateTime from = fromUtc.ToLocalTime(), now = DateTime.Now;
            int months = (now.Year - from.Year) * 12 + now.Month - from.Month;
            if (from.AddMonths(months) > now) months--;
            if (months < 1) return Span(now - from);
            return Join((months / 12, "year"), (months % 12, "month"), ((now - from.AddMonths(months)).Days, "day"));
        }

        static string Join(params (int Count, string Unit)[] parts)
        {
            int first = Array.FindIndex(parts, p => p.Count > 0);
            if (first < 0) return Count(0, parts[parts.Length - 1].Unit);
            string text = Count(parts[first].Count, parts[first].Unit);
            return first + 1 < parts.Length && parts[first + 1].Count > 0
                ? text + " " + Count(parts[first + 1].Count, parts[first + 1].Unit)
                : text;
        }

        public static string Count(int number, string unit) => number + " " + unit + (number == 1 ? "" : "s");

        public static string List(IEnumerable<string> names)
        {
            var all = names.ToList();
            if (all.Count < 2) return all.FirstOrDefault() ?? "";
            return string.Join(", ", all.Take(all.Count - 1)) + " and " + all[all.Count - 1];
        }

        // The placeholders any message about a viewer may use. Unknown ones are null, which skips the variant.
        // So are single streams and messages, because the wording around them is plural.
        public static string[] About(Viewer viewer, params string[] more)
        {
            bool counted = viewer != null && !viewer.OptOut;
            string[] facts =
            {
                "user", viewer?.Name,
                "login", viewer?.Login,
                "followtime", counted && viewer.FollowedUtc is DateTime followed ? Since(followed) : null,
                "watchtime", counted && viewer.Minutes >= 5 ? Span(TimeSpan.FromMinutes(viewer.Minutes)) : null,
                "streams", counted && viewer.Streams > 1 ? viewer.Streams.ToString() : null,
                "messages", counted && viewer.Messages > 1 ? viewer.Messages.ToString("N0", CultureInfo.InvariantCulture) : null,
                "focus", counted && viewer.FocusSessions > 0 ? viewer.FocusSessions.ToString() : null,
                "since", counted ? Dates.Full(viewer.FirstSeenUtc) : null
            };
            return more.Concat(facts).ToArray();
        }
    }
}
