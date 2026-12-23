using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CozyBot
{
    sealed class StreamRows
    {
        public List<Sample> Samples;
        public List<Attendance> Attendance;
        public List<StreamEvent> Events;
    }

    sealed class PastStream
    {
        public PastStream(StreamRecord record, StreamFigures figures)
        {
            Record = record;
            Figures = figures;
        }

        public StreamRecord Record { get; }
        public StreamFigures Figures { get; }

        public bool Comparable => Record.Complete && !Record.Exclude && Record.LengthMinutes >= StreamHistory.MinMinutes;
    }

    // Reads what the recorder stored, a little at a time on the loop. The awaited parts continue on another
    // thread, so nothing after the first await may touch the bot except through the loop again.
    sealed class StreamHistory
    {
        public const int MinMinutes = 30;
        const int PageSize = 100;

        readonly Bot bot;

        public StreamHistory(Bot bot) => this.bot = bot;

        // A stream that was running for a few minutes, or that she left out, isn't a chance to come back.
        static bool CouldAttend(StreamRecord stream) =>
            stream.EndUtc != null && !stream.Exclude && stream.LengthMinutes >= MinMinutes;

        // Finished streams, oldest first, with their figures.
        public async Task<List<PastStream>> Load()
        {
            int attendMinutes = await bot.Loop.Ask(() => bot.Options.General.AttendMinutes).ConfigureAwait(false);
            List<StreamRecord> streams = await Finished().ConfigureAwait(false);
            Dictionary<int, StreamFigures> cached = await Cached(streams).ConfigureAwait(false);
            var attendees = new Dictionary<int, HashSet<string>>();
            var past = new List<PastStream>(streams.Count);
            for (int i = 0; i < streams.Count; i++)
            {
                List<int> next = NextAfter(streams, i);
                cached.TryGetValue(streams[i].Id, out StreamFigures figures);
                if (figures == null || !StillTrue(figures, streams[i], next, attendMinutes))
                {
                    figures = await Work(streams[i], figures, next, attendMinutes, attendees).ConfigureAwait(false);
                    StreamFigures fresh = figures;
                    // After a crash the totals are filled in a minute after the bot starts.
                    if (streams[i].Totals != null) await bot.Loop.Ask(() => Collection.Upsert(fresh)).ConfigureAwait(false);
                }
                past.Add(new PastStream(streams[i], figures));
            }
            return past;
        }

        // The stream on air now, worked out from what is saved so far and not kept.
        public async Task<PastStream> LoadRunning(int id, StreamRows rows)
        {
            StreamRecord stream = await bot.Loop.Ask(() => bot.Store.Streams.FindById(id)).ConfigureAwait(false);
            int attendMinutes = await bot.Loop.Ask(() => bot.Options.General.AttendMinutes).ConfigureAwait(false);
            return new PastStream(stream, new FigureMaker(stream, rows, attendMinutes, new()).Make());
        }

        public Task<StreamRows> Rows(int id, bool attendance = true) => bot.Loop.Ask(() => new StreamRows
        {
            Samples = bot.Store.Samples.Find(s => s.StreamId == id).OrderBy(s => s.Minute).ToList(),
            Attendance = attendance ? bot.Store.Attendance.Find(a => a.StreamId == id).ToList() : null,
            Events = bot.Store.Events.Find(e => e.StreamId == id).OrderBy(e => e.Utc).ToList()
        });

        public async Task<HashSet<string>> Attendees(int id)
        {
            (List<Attendance> rows, int minutes) = await bot.Loop.Ask(() =>
                (bot.Store.Attendance.Find(a => a.StreamId == id).ToList(), bot.Options.General.AttendMinutes)).ConfigureAwait(false);
            return new HashSet<string>(rows.Where(a => FigureMaker.Attended(a, minutes)).Select(a => a.Viewer));
        }

        // The streams people had a chance to attend, newest first.
        public static IEnumerable<PastStream> Attendable(IEnumerable<PastStream> past) => past.Reverse().Where(p => CouldAttend(p.Record));

        LiteDB.ILiteCollection<StreamFigures> Collection => bot.Store.Of<StreamFigures>("streamfigures");

        async Task<List<StreamRecord>> Finished()
        {
            var streams = new List<StreamRecord>();
            for (int last = 0; ;)
            {
                int after = last;
                List<StreamRecord> page = await bot.Loop.Ask(() =>
                    bot.Store.Streams.Query().Where(s => s.Id > after).OrderBy(s => s.Id).Limit(PageSize).ToList()).ConfigureAwait(false);
                if (page.Count == 0) break;
                last = page[page.Count - 1].Id;
                streams.AddRange(page.Where(s => s.EndUtc != null));
            }
            streams.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
            return streams;
        }

        async Task<Dictionary<int, StreamFigures>> Cached(List<StreamRecord> streams)
        {
            var cached = new Dictionary<int, StreamFigures>();
            for (int start = 0; start < streams.Count; start += PageSize)
            {
                int from = start;
                List<StreamFigures> page = await bot.Loop.Ask(() =>
                {
                    var found = new List<StreamFigures>();
                    for (int i = from; i < streams.Count && i < from + PageSize; i++)
                        if (Collection.FindById(streams[i].Id) is StreamFigures row) found.Add(row);
                    return found;
                }).ConfigureAwait(false);
                foreach (StreamFigures row in page) cached[row.Id] = row;
            }
            return cached;
        }

        static List<int> NextAfter(List<StreamRecord> streams, int index)
        {
            var next = new List<int>(FigureMaker.ReturnStreams);
            for (int i = index + 1; i < streams.Count && next.Count < FigureMaker.ReturnStreams; i++)
                if (CouldAttend(streams[i])) next.Add(streams[i].Id);
            return next;
        }

        // Start and end are compared too: numbers start again after "Start over", and a short drop reopens a stream.
        static bool StillTrue(StreamFigures figures, StreamRecord stream, List<int> next, int attendMinutes) =>
            figures.Version == FigureMaker.Version && figures.AttendMinutes == attendMinutes && SameStream(figures, stream) && figures.Next.SequenceEqual(next)
            && figures.FollowerChange == FollowerChange(stream);

        // The closing total can arrive after the stream's figures were first worked out.
        static int? FollowerChange(StreamRecord stream) => stream.FollowersEnd - stream.FollowersStart;

        static bool SameStream(StreamFigures figures, StreamRecord stream) =>
            figures.StartUtc == stream.StartUtc && figures.EndUtc == stream.EndUtc;

        async Task<StreamFigures> Work(StreamRecord stream, StreamFigures old, List<int> next, int attendMinutes, Dictionary<int, HashSet<string>> attendees)
        {
            StreamRows rows = await Rows(stream.Id).ConfigureAwait(false);
            bool purged = rows.Samples.Count == 0 && rows.Attendance.Count == 0;
            StreamFigures figures = old;
            if (!purged || old == null || !SameStream(old, stream))
            {
                var later = new List<HashSet<string>>();
                foreach (int id in next)
                {
                    if (!attendees.TryGetValue(id, out HashSet<string> people)) attendees[id] = people = await Attendees(id).ConfigureAwait(false);
                    later.Add(people);
                }
                figures = new FigureMaker(stream, rows, attendMinutes, later).Make();
            }
            figures.Version = FigureMaker.Version;
            figures.AttendMinutes = attendMinutes;
            figures.Next = next;
            figures.FollowerChange = FollowerChange(stream);
            return figures;
        }
    }
}
