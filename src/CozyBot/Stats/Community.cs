using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    sealed class CommunityPerson
    {
        public string Key;
        public string Name;
        public int Streams;
        public int Minutes;
        public DateTime LastSeenUtc;
        public string Text;
    }

    // Regulars, people who are nearly regulars, and people who used to come and haven't lately.
    sealed class Community
    {
        public const int StreamsNeeded = 15;
        const int Recent = 5;
        const int AttendedBefore = 3;
        const int CloseBy = 3;
        const int ActiveDays = 30;

        public int Streams;
        public int RegularStreams;
        public List<CommunityPerson> Regulars;
        public List<CommunityPerson> AlmostRegulars;
        public List<CommunityPerson> MissingLately;
        public Locked MissingLocked;

        // attendees: who came to each of the last 15 streams, newest first. Shorter when there haven't been 15.
        // hereNow: who has come to the stream on air.
        public static Community Make(List<Viewer> viewers, List<HashSet<string>> attendees, HashSet<string> hereNow, IEnumerable<PastStream> past, int regularStreams)
        {
            var counted = viewers.Where(v => v.Counted && v.Streams > 0).ToList();
            DateTime active = DateTime.UtcNow.AddDays(-ActiveDays);
            var activeStreams = new HashSet<int>(past.Where(p => p.Record.StartUtc >= active).Select(p => p.Record.Id));
            Locked locked = Locked.Until(attendees.Count, StreamsNeeded);
            return new Community
            {
                Streams = past.Count(),
                RegularStreams = regularStreams,
                Regulars = counted.Where(v => v.Streams >= regularStreams)
                    .OrderByDescending(v => v.LastSeenUtc).Select(v => Person(v, Words.Count(v.Streams, "stream"))).ToList(),
                AlmostRegulars = counted.Where(v => v.Streams < regularStreams && v.Streams >= regularStreams - CloseBy && activeStreams.Contains(v.LastStreamId))
                    .OrderByDescending(v => v.Streams).ThenByDescending(v => v.LastSeenUtc)
                    .Select(v => Person(v, Words.Count(regularStreams - v.Streams, "more stream") + " to become a regular")).ToList(),
                MissingLocked = locked,
                MissingLately = locked == null ? Missing(counted.Where(v => !hereNow.Contains(v.Key)), attendees) : new()
            };
        }

        static List<CommunityPerson> Missing(IEnumerable<Viewer> viewers, List<HashSet<string>> attendees)
        {
            var lately = new HashSet<string>(attendees.Take(Recent).SelectMany(a => a));
            List<HashSet<string>> before = attendees.Skip(Recent).ToList();
            var missing = new List<CommunityPerson>();
            foreach (Viewer viewer in viewers)
            {
                if (lately.Contains(viewer.Key)) continue;
                int came = before.Count(a => a.Contains(viewer.Key));
                if (came >= AttendedBefore) missing.Add(Person(viewer, $"Came to {came} of 10 streams, and none of the last {Recent}"));
            }
            return missing.OrderByDescending(p => p.LastSeenUtc).ToList();
        }

        static CommunityPerson Person(Viewer viewer, string text) => new()
        {
            Key = viewer.Key, Name = viewer.Name, Streams = viewer.Streams, Minutes = viewer.Minutes, LastSeenUtc = viewer.LastSeenUtc, Text = text
        };
    }
}
