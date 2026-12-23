using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // Minute samples, attendance and chat counts, and the totals when a stream ends.
    public sealed class Recorder : Module
    {
        const int GoneAfter = 10;
        const int LongestListGap = 10;
        static readonly TimeSpan CountFresh = TimeSpan.FromMinutes(3);
        static readonly TimeSpan ListFresh = TimeSpan.FromMinutes(LongestListGap + 1);
        static readonly TimeSpan StillHereAfterChat = TimeSpan.FromMinutes(10);

        readonly Attendees attendees;
        readonly SupportEvents support;
        readonly List<Sample> unsaved = new();
        readonly HashSet<string> chatters = new();
        readonly Dictionary<string, DateTime> chatted = new();
        HashSet<string> listed = new();
        DateTime listUtc;
        DateTime? creditedUtc;
        DateTime updateUtc;
        DateTime countUtc;
        int? youTubeViewers;
        int messages;
        bool sharedChat;
        bool lookupFailed;
        int notListed;
        Sample last;
        Loop.Timer saving;
        Loop.Timer sampling;

        public Recorder(Bot bot, Attendees attendees) : base(bot)
        {
            this.attendees = attendees;
            support = new SupportEvents(bot, attendees);
        }

        public override void Start()
        {
            Bot.Live.Started += Begin;
            Bot.Live.Ended += End;
            Bot.Heard += Count;
            Bot.On(EventType.TwitchPresentViewers, TakeList);
            Bot.On(EventType.TwitchViewerCountUpdate, e => { updateUtc = e.Utc; SetViewers(e.Number("viewerCount")); });
            Bot.On(EventType.YouTubeStatisticsUpdated, e => youTubeViewers = e.Number("concurrentViewers"));
            Bot.On(EventType.TwitchSharedChatSessionBegin, e => SetSharedChat(true));
            Bot.On(EventType.TwitchSharedChatSessionEnd, e => SetSharedChat(false));
            support.Start();
            Bot.Loop.Every(TimeSpan.FromMinutes(5), UpdatePresent);
            // By then Live has heard from Twitch and closed a stream that a crash left open.
            Bot.Started += () => Bot.Loop.After(TimeSpan.FromMinutes(1), FinishLeftovers);
        }

        public override void Stop()
        {
            if (Bot.Live.Stream == null) return;
            TakeSample(Bot.Live.Minute);
            Save();
        }

        void Begin()
        {
            StreamRecord stream = Bot.Live.Stream;
            stream.Totals = null;
            Bot.Live.Save();
            FinishLeftovers();
            attendees.Open();
            int id = stream.Id;
            last = Store.Samples.Find(s => s.StreamId == id).OrderByDescending(s => s.Minute).FirstOrDefault();
            creditedUtc = null;
            updateUtc = countUtc = default;
            youTubeViewers = null;
            messages = 0;
            chatters.Clear();
            sharedChat = lookupFailed = false;
            notListed = 0;

            saving = Bot.Loop.Every(TimeSpan.FromSeconds(30), Save);
            PlanSample();
            AskViewers();
            if (stream.FollowersStart == null) AskFollowers(id, (record, total) => record.FollowersStart = total);
        }

        void End()
        {
            saving.Cancel();
            sampling.Cancel();
            TakeSample(Bot.Live.Minute);
            Save();
            attendees.Close();
            Finish(Bot.Live.Stream);
            AskFollowers(Bot.Live.StreamId, (record, total) => record.FollowersEnd = total);
        }

        // The number arrives after the stream record may have been saved, closed or reopened.
        void AskFollowers(int streamId, Action<StreamRecord, int> set)
        {
            if (!Bot.Twitch.Ready) return;
            Bot.Loop.Background(() => Bot.Twitch.FollowerTotal(), total =>
            {
                StreamRecord record = Bot.Live.StreamId == streamId ? Bot.Live.Stream : Store.Streams.FindById(streamId);
                if (record == null) return;
                set(record, total);
                Store.Streams.Update(record);
            }, e => Bot.Log.Warn("Couldn't read the follower total: " + e.Message));
        }

        void PlanSample()
        {
            int minute = Bot.Live.Minute;
            sampling = Bot.Loop.At(Bot.Live.Stream.StartUtc.AddMinutes(minute + 1), () =>
            {
                TakeSample(minute);
                if (DateTime.UtcNow - updateUtc > CountFresh) AskViewers();
                PlanSample();
            });
        }

        void TakeSample(int minute)
        {
            DateTime now = DateTime.UtcNow;
            // The last sample is taken when Live already says offline.
            // After a short drop or a restart the same minute can come round twice.
            bool again = last?.Minute == minute;
            if (!again)
            {
                last = new Sample { StreamId = Bot.Live.StreamId, Minute = minute };
                unsaved.Add(last);
                if (sharedChat) Bot.Live.Stream.SharedChatMinutes++;
            }
            last.Viewers = now - countUtc < CountFresh ? Bot.Live.Viewers : last.Viewers;
            last.ChatList = now - listUtc < ListFresh ? listed.Count : last.ChatList;
            last.YouTubeViewers = Bot.Live.OnYouTube || !Bot.Live.IsLive ? youTubeViewers : last.YouTubeViewers;
            last.Messages += messages;
            last.Chatters = Math.Max(last.Chatters, chatters.Count);
            if (again && last.Id != 0) Store.Samples.Update(last);
            messages = 0;
            chatters.Clear();
        }

        // How often Twitch's own update arrives isn't documented, so the bot asks when it stays away.
        void AskViewers()
        {
            if (!Bot.Live.OnTwitch || !Bot.Twitch.Ready) return;
            int stream = Bot.Live.StreamId;
            Bot.Loop.Background(() => Bot.Twitch.CurrentStream(), now =>
            {
                if (Bot.Live.StreamId != stream) return;
                if (now != null) { notListed = 0; SetViewers(now.Viewers); }
                // The offline event got lost, for example because her internet dropped.
                else if (++notListed >= GoneAfter) Bot.Live.GoOffline(Platform.Twitch);
            }, e =>
            {
                if (!lookupFailed) Bot.Log.Warn("Couldn't ask Twitch for the viewer count: " + e.Message);
                lookupFailed = true;
            });
        }

        void SetViewers(int count)
        {
            if (!Bot.Live.IsLive) return;
            countUtc = DateTime.UtcNow;
            if (Bot.Live.Viewers == count) return;
            Bot.Live.Viewers = count;
            Bot.Web.Push("live", Bot.Live.State());
        }

        void SetSharedChat(bool on)
        {
            sharedChat = on;
            Bot.Live.Record("shared_chat", null, 0, on ? "start" : "end");
        }

        void Count(ChatMessage message)
        {
            if (message.Is(Roles.Streamer) || message.Source.IsTest) return;
            DateTime now = DateTime.UtcNow;
            Viewer viewer = Bot.Viewers.See(message.ViewerKey, message.Login, message.Name);
            chatted[viewer.Key] = now;
            Bot.Present.Add(viewer.Key);
            if (message.Source.Has("inSharedChat")) sharedChat = message.Source.Flag("inSharedChat");
            if (!viewer.OptOut)
            {
                viewer.Roles = message.Roles;
                viewer.FirstChatUtc ??= now;
            }

            if (Bot.Live.Stream == null) return;
            messages++;
            chatters.Add(viewer.Key);
            if (attendees.Of(viewer) is not Attendance row) return;
            row.Messages++;
            viewer.Messages++;
            Attendees.AddEmotes(row, message.Emotes);
        }

        void TakeList(Event e)
        {
            if (e.Raw("users") is not IEnumerable<Dictionary<string, object>> users) return;
            bool counts = Bot.Live.OnTwitch && !e.IsTest;
            int minutes = counts ? MinutesSinceList(e.Utc) : 0;
            var here = new HashSet<string>();
            foreach (Dictionary<string, object> entry in users)
            {
                var user = new Event(e.Type, entry);
                string id = user.Text("id"), login = user.Text("userName");
                if (id.Length == 0 || Bot.Twitch.IsOwnAccount(id) || Bot.People.IsIgnored(Platform.Twitch, id, login)) continue;
                string key = Viewer.KeyFor(Platform.Twitch, id);
                here.Add(key);
                if (counts) Credit(key, user, id, login, listed.Contains(key) ? minutes : Math.Min(minutes, 1));
            }
            listed = here;
            listUtc = e.Utc;
            UpdatePresent();
        }

        void Credit(string key, Event user, string id, string login, int minutes)
        {
            Viewer viewer = Bot.Viewers.See(key, login, user.Text("display", login));
            if (!viewer.OptOut)
                viewer.Roles = Bot.People.RolesFor(Platform.Twitch, id, user.Number("role"), user.Flag("isSubscribed"), false, false);
            if (attendees.Of(viewer) is not Attendance row) return;
            row.Minutes += minutes;
            viewer.Minutes += minutes;
        }

        // Streamer.bot sends the list every 1 to 10 minutes, as she sets it.
        int MinutesSinceList(DateTime now)
        {
            if (creditedUtc is not DateTime from)
            {
                creditedUtc = now;
                return 1;
            }
            if ((now - from).TotalMinutes >= LongestListGap)
            {
                creditedUtc = now;
                return LongestListGap;
            }
            int minutes = (int)Math.Round((now - from).TotalMinutes);
            creditedUtc = from.AddMinutes(minutes);
            return minutes;
        }

        // Twitch's list lags, so people who just spoke are here too.
        void UpdatePresent()
        {
            DateTime now = DateTime.UtcNow;
            foreach (string gone in chatted.Where(c => now - c.Value > StillHereAfterChat).Select(c => c.Key).ToList()) chatted.Remove(gone);
            Bot.Present.Clear();
            if (now - listUtc < ListFresh) Bot.Present.UnionWith(listed);
            Bot.Present.UnionWith(chatted.Keys);
        }

        void Save()
        {
            Store.InTransaction(() =>
            {
                if (unsaved.Count > 0) Store.Samples.Insert(unsaved);
                attendees.Save();
                Bot.Viewers.Save();
            });
            unsaved.Clear();
        }

        void FinishLeftovers()
        {
            foreach (StreamRecord stream in Store.Streams.Find(s => s.EndUtc != null && s.Totals == null).OrderBy(s => s.Id).ToList())
            {
                Finish(stream);
                Store.Streams.Update(stream);
            }
        }

        void Finish(StreamRecord stream)
        {
            int id = stream.Id;
            List<Attendance> rows = Store.Attendance.Find(a => a.StreamId == id).ToList();
            CreditVisits(stream, rows);
            stream.Totals = Totals.Of(Store, id, rows);
        }

        // LastStreamId keeps a stream that ended twice from counting twice.
        void CreditVisits(StreamRecord stream, List<Attendance> rows)
        {
            int id = stream.Id, shortest = Options.General.AttendMinutes;
            int previous = Store.Streams.Find(s => s.Id < id && s.LengthMinutes >= shortest && s.Exclude == false).Max(s => (int?)s.Id) ?? 0;
            foreach (Attendance row in rows)
            {
                Viewer viewer = Bot.Viewers.Find(row.Viewer);
                if (viewer == null || !viewer.Counted || viewer.LastStreamId == id) continue;
                viewer.Streak = viewer.LastStreamId > 0 && viewer.LastStreamId >= previous ? viewer.Streak + 1 : 1;
                viewer.LongestStreak = Math.Max(viewer.LongestStreak, viewer.Streak);
                viewer.Streams++;
                viewer.LastStreamId = id;
                Bot.Viewers.Changed(viewer);
            }
            Bot.Viewers.Save();
        }
    }
}
