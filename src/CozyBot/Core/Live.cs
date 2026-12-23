using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface.Model;

namespace CozyBot
{
    // What is on air now, and the record of the current stream.
    public sealed class Live
    {
        static readonly TimeSpan ShortDrop = TimeSpan.FromMinutes(10);
        static readonly TimeSpan AskAgain = TimeSpan.FromMinutes(2);
        static readonly TimeSpan AfterNoAnswer = TimeSpan.FromSeconds(20);
        readonly Bot bot;
        Loop.Timer askAgain;
        Loop.Timer refreshAgain;
        bool youTubeRestored;

        public Live(Bot bot) => this.bot = bot;

        public bool OnTwitch { get; private set; }
        public bool OnYouTube { get; private set; }
        public bool IsLive => OnTwitch || OnYouTube;
        public StreamRecord Stream { get; private set; }
        public int StreamId => Stream?.Id ?? 0;
        public int Minute => Stream == null ? 0 : (int)(DateTime.UtcNow - Stream.StartUtc).TotalMinutes;
        public string Title { get; private set; } = "";
        public string Category { get; private set; } = "";
        public string CategoryId { get; private set; } = "";
        public List<string> Tags { get; private set; } = new();
        public string Type { get; private set; } = "";
        public DateTime InfoChangedUtc { get; private set; } = DateTime.UtcNow;
        public int? Viewers { get; set; }

        public event Action Started;
        public event Action Ended;
        public event Action InfoChanged;
        // A YouTube stream was already on when the bot started. Runs once the title is known.
        public event Action YouTubeRestored;
        public event Action<StreamEvent> Recorded;

        public void Subscribe()
        {
            bot.On(EventType.TwitchStreamOnline, e =>
            {
                SetInfo(Title, e.Text("game"), e.Text("gameId"), TagsOf(e));
                GoLive(Platform.Twitch, e.Time("startedAt") ?? e.Utc, null);
                RefreshInfo();
            });
            bot.On(EventType.TwitchBroadcasterAuthenticated, e => CatchUp());
            bot.On(EventType.TwitchStreamOffline, e => GoOffline(Platform.Twitch));
            bot.On(EventType.TwitchStreamUpdate, e =>
                SetInfo(e.Text("status", Title), e.Text("gameName", Category), e.Text("gameId", CategoryId), Tags));
            bot.On(EventType.YouTubeBroadcastStarted, e => GoLive(Platform.YouTube, e.Time("startedAt") ?? e.Utc, e.Text("broadcast.id", null)));
            bot.On(EventType.YouTubeBroadcastEnded, e => GoOffline(Platform.YouTube));
        }

        static List<string> TagsOf(Event e) =>
            e.Raw("tags") is IEnumerable<string> tags ? tags.ToList() : e.Text("tagsDelimited").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();

        // Asks what is on air, for when the bot starts or she signs in mid-stream. Twitch goes first,
        // because it knows when the stream started. An unfinished record stays open until both have answered.
        public void CatchUp()
        {
            askAgain?.Cancel();
            if (!bot.Twitch.Ready) { AskYouTube(false); return; }
            bot.Loop.Background(() => bot.Twitch.CurrentStream(), now =>
            {
                if (now == null) { AskYouTube(true); return; }
                SetInfo(now.Title, now.Category, now.CategoryId, now.Tags);
                StreamRecord open = Leftover();
                if (open != null && open.TwitchId == now.Id && !IsLive) Resume(open, Platform.Twitch);
                else GoLive(Platform.Twitch, now.StartedUtc, now.Id);
                AskYouTube(true);
            }, e =>
            {
                bot.Log.Warn("Couldn't ask Twitch whether the stream is on: " + e.Message);
                // Those two need her to sign in again, which asks again too.
                if (e is not TwitchRefusedException { Status: 401 or 403 }) askAgain = bot.Loop.After(AfterNoAnswer, CatchUp);
                AskYouTube(false);
            });
        }

        void AskYouTube(bool twitchAnswered)
        {
            bot.Loop.Background(() => bot.Cph.YouTubeGetLatestMonitoredBroadcast(), Answered, e =>
            {
                // Streamer.bot fails this way when YouTube isn’t signed in.
                if (e is NullReferenceException) { Answered(null); return; }
                bot.Log.Warn("Couldn't ask YouTube whether the stream is on: " + e.Message);
                if (twitchAnswered) RefreshInfo();
            });

            void Answered(YouTubeBroadcastInfo now)
            {
                if (string.Equals(now?.Status, "live", StringComparison.OrdinalIgnoreCase)) RestoreYouTube(now.Id);
                else if (twitchAnswered) CloseLeftover();
                if (twitchAnswered || OnYouTube) RefreshInfo();
            }
        }

        void RestoreYouTube(string id)
        {
            if (OnYouTube) return;
            youTubeRestored = true;
            StreamRecord open = Leftover();
            if (open != null && open.YouTubeId == id && !IsLive) Resume(open, Platform.YouTube);
            // YouTube doesn't tell when it went live.
            else GoLive(Platform.YouTube, DateTime.UtcNow, id);
        }

        StreamRecord Leftover()
        {
            int current = StreamId;
            return bot.Store.Streams.FindOne(s => s.EndUtc == null && s.Id != current);
        }

        // The online event has no title and no stream id, and tag changes send no event.
        public void RefreshInfo()
        {
            refreshAgain?.Cancel();
            if (!bot.Twitch.Ready) return;
            bot.Loop.Background(() => (bot.Twitch.ChannelInfo(), OnTwitch && Stream?.TwitchId == null ? bot.Twitch.CurrentStream() : null), now =>
            {
                SetInfo(now.Item1.Title, now.Item1.Category, now.Item1.CategoryId, now.Item1.Tags);
                if (youTubeRestored) { youTubeRestored = false; YouTubeRestored?.Invoke(); }
                if (!OnTwitch || Stream == null || Stream.TwitchId != null) return;
                // Twitch lists a new stream a little late.
                if (now.Item2 == null) { refreshAgain?.Cancel(); refreshAgain = bot.Loop.After(AskAgain, RefreshInfo); return; }
                Stream.TwitchId = now.Item2.Id;
                Save();
            }, e =>
            {
                bot.Log.Warn("Couldn't read the channel info: " + e.Message);
                if (e is TwitchRefusedException { Status: 401 or 403 }) return;
                refreshAgain?.Cancel();
                refreshAgain = bot.Loop.After(AfterNoAnswer, RefreshInfo);
            });
        }

        void Resume(StreamRecord record, Platform platform)
        {
            Stream = record;
            if (platform == Platform.Twitch) OnTwitch = true; else OnYouTube = true;
            RestoreInfo(record);
            int last = bot.Store.Samples.Find(s => s.StreamId == record.Id).Select(s => s.Minute).DefaultIfEmpty(0).Max();
            int gap = Math.Max(0, Minute - last - 1);
            record.GapMinutes += gap;
            Record("restart");
            if (gap > 0) Record("gap", null, gap);
            Save();
            Started?.Invoke();
            bot.Web.Push("live", State());
        }

        void RestoreInfo(StreamRecord record)
        {
            Segment last = record.Segments[record.Segments.Count - 1];
            if (Type.Length == 0) Type = last.Type;
            if (Title.Length > 0 || Category.Length > 0) return;
            (Title, Category, CategoryId, Tags) = (last.Title, last.Category, last.CategoryId, last.Tags);
        }

        void CloseLeftover()
        {
            StreamRecord record = Leftover();
            if (record == null) return;
            int last = bot.Store.Samples.Find(s => s.StreamId == record.Id).Select(s => s.Minute).DefaultIfEmpty(0).Max();
            record.EndUtc = record.StartUtc.AddMinutes(last);
            record.LengthMinutes = last;
            record.Complete = false;
            bot.Store.Streams.Update(record);
        }

        void GoLive(Platform platform, DateTime startedUtc, string id)
        {
            CloseLeftover();
            bool already = IsLive;
            if (platform == Platform.Twitch) OnTwitch = true; else OnYouTube = true;
            if (already && Stream != null)
            {
                Mark(Stream, platform, id);
                Save();
                bot.Web.Push("live", State());
                return;
            }

            StreamRecord last = bot.Store.Streams.FindOne(LiteDB.Query.All("_id", LiteDB.Query.Descending));
            if (last?.EndUtc > DateTime.UtcNow - ShortDrop) { Reopen(last, platform, id); return; }

            DateTime local = startedUtc.ToLocalTime();
            Stream = new StreamRecord
            {
                StartUtc = startedUtc,
                LocalDate = local.ToString("yyyy-MM-dd"),
                Weekday = local.DayOfWeek,
                LocalStartMinute = local.Hour * 60 + local.Minute,
                Type = Type,
                Complete = true
            };
            Mark(Stream, platform, id);
            Stream.Segments.Add(NewSegment(startedUtc));
            bot.Store.Streams.Insert(Stream);
            Started?.Invoke();
            bot.Web.Push("live", State());
        }

        static void Mark(StreamRecord record, Platform platform, string id)
        {
            if (platform == Platform.Twitch) { record.OnTwitch = true; record.TwitchId ??= id; }
            else { record.OnYouTube = true; record.YouTubeId = id ?? record.YouTubeId; }
        }

        // A dropped connection isn't a new stream. Ended has already run once for this record.
        void Reopen(StreamRecord record, Platform platform, string id)
        {
            int gap = (int)Math.Ceiling((DateTime.UtcNow - record.EndUtc.Value).TotalMinutes);
            Stream = record;
            record.EndUtc = null;
            // Twitch gives the stream a new id each time.
            if (platform == Platform.Twitch) record.TwitchId = null;
            Mark(record, platform, id);
            RestoreInfo(record);
            record.GapMinutes += gap;
            record.Segments.Add(NewSegment(DateTime.UtcNow));
            Record("gap", null, gap);
            Save();
            Started?.Invoke();
            bot.Web.Push("live", State());
        }

        public void GoOffline(Platform platform)
        {
            if (platform == Platform.Twitch) OnTwitch = false; else OnYouTube = false;
            if (IsLive || Stream == null) return;
            DateTime now = DateTime.UtcNow;
            Stream.EndUtc = now;
            Stream.LengthMinutes = Minute;
            Stream.Complete = Stream.GapMinutes <= 10;
            Stream.Segments[Stream.Segments.Count - 1].EndUtc = now;
            Stream.Type = LongestType(Stream);
            Ended?.Invoke();
            Save();
            Stream = null;
            Viewers = null;
            bot.Web.Push("live", State());
        }

        public void SetInfo(string title, string category, string categoryId, List<string> tags)
        {
            bool newTitle = title != Title, newCategory = category != Category, newTags = !tags.SequenceEqual(Tags);
            if (!newTitle && !newCategory && !newTags) return;
            Title = title;
            Category = category;
            CategoryId = categoryId;
            Tags = tags;
            InfoChangedUtc = DateTime.UtcNow;
            if (newCategory && bot.Options.General.TypeByCategory.TryGetValue(category, out string type)) Type = type;
            if (newTitle) Record("title", null, 0, title);
            if (newCategory) Record("category", null, 0, category);
            if (newTags) Record("tags", null, 0, string.Join(", ", tags));
            NextSegment();
        }

        public void SetType(string type)
        {
            if (type == Type) return;
            Type = type;
            Record("mode", null, 0, type);
            NextSegment();
        }

        void NextSegment()
        {
            if (Stream != null)
            {
                DateTime now = DateTime.UtcNow;
                Stream.Segments[Stream.Segments.Count - 1].EndUtc = now;
                Stream.Segments.Add(NewSegment(now));
                Stream.Type = LongestType(Stream);
                Save();
            }
            InfoChanged?.Invoke();
            bot.Web.Push("live", State());
        }

        // Time without a type only counts when there was no other.
        static string LongestType(StreamRecord record) => record.Segments.GroupBy(s => s.Type)
            .OrderByDescending(g => !string.IsNullOrEmpty(g.Key))
            .ThenByDescending(g => g.Sum(s => ((s.EndUtc ?? DateTime.UtcNow) - s.StartUtc).TotalMinutes))
            .First().Key;

        // Past streams follow a type to its new name, so they can still be compared.
        public void RenameType(string from, string to)
        {
            if (Type == from) Type = to;
            foreach (StreamRecord row in bot.Store.Streams.FindAll().ToList())
            {
                StreamRecord record = row.Id == StreamId ? Stream : row;
                List<Segment> segments = record.Segments.Where(s => s.Type == from).ToList();
                if (segments.Count == 0 && record.Type != from) continue;
                foreach (Segment segment in segments) segment.Type = to;
                if (record.Type == from) record.Type = to;
                bot.Store.Streams.Update(record);
            }
            bot.Web.Push("live", State());
        }

        Segment NewSegment(DateTime start) => new()
        {
            StartUtc = start, Title = Title, Category = Category, CategoryId = CategoryId, Tags = Tags, Type = Type
        };

        // Events outside a stream are not kept.
        public void Record(string kind, string viewer = null, int amount = 0, string detail = null)
        {
            if (Stream == null) return;
            if (viewer != null && bot.Viewers.Find(viewer)?.Counted == false) viewer = null;
            var row = new StreamEvent { StreamId = StreamId, Utc = DateTime.UtcNow, Minute = Minute, Kind = kind, Viewer = viewer, Amount = amount, Detail = detail };
            bot.Store.Events.Insert(row);
            Recorded?.Invoke(row);
        }

        public void Save()
        {
            if (Stream != null) bot.Store.Streams.Update(Stream);
        }

        public object State() => new
        {
            IsLive, OnTwitch, OnYouTube, StartedUtc = Stream?.StartUtc, Title, Category, CategoryId, Tags, Type, Viewers, StreamId
        };
    }
}
