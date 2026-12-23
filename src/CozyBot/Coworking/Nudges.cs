using System;
using System.Linq;

namespace CozyBot
{
    // Silent cards about the title, old stream info and breaks, and the pop-up controls on Home.
    public sealed class Nudges : Module
    {
        const string BreakKey = "nudgeBreak";
        const string PauseKey = "nudgesPausedUntil";
        const string TitleKey = "nudgeTitleStream";

        sealed class BreakMemory
        {
            public int StreamId { get; set; }
            public DateTime? LastBreakUtc { get; set; }
            public DateTime? NudgedUtc { get; set; }
        }

        BreakMemory rest;
        DateTime staleHandledUtc;
        Loop.Timer staleTimer;
        Loop.Timer breakTimer;

        public Nudges(Bot bot) : base(bot) { }

        public override void Start()
        {
            rest = Store.GetState<BreakMemory>(BreakKey) ?? new BreakMemory();
            if (Store.GetState<DateTime?>(PauseKey) is DateTime until && until > DateTime.UtcNow) Bot.Popups.Pause(until - DateTime.UtcNow);
            Bot.Live.Started += OnLive;
            Bot.Live.Ended += Plan;
            Bot.Live.InfoChanged += Plan;
            Bot.Settings.Watch("nudges", Plan);
            Bot.Hooks.Signaled += name => { if (name == "focusBreak") OnBreak(); else if (name == "startOver") StartOver(); };

            Bot.Web.Get("popups", r => Bot.Popups.State());
            Bot.Web.Post("popups/dismiss", r => { Bot.Popups.Dismiss((string)r.Data["id"]); return Bot.Popups.State(); });
            Bot.Web.Post("popups/press", r => { Bot.Popups.Press((string)r.Data["id"]); return Bot.Popups.State(); });
            Bot.Web.Post("popups/pause", r => Pause((int?)r.Data["minutes"] ?? 0));
            Bot.Web.Post("popups/test", r => { Bot.Popups.Test(); return Bot.Popups.State(); });
        }

        object Pause(int minutes)
        {
            if (minutes < 0 || minutes > 1440) throw new InvalidValueException("Use a number from 0 to 1440 minutes.");
            Bot.Popups.Pause(minutes == 0 ? null : TimeSpan.FromMinutes(minutes));
            Store.SetState(PauseKey, Bot.Popups.PausedUntilUtc);
            return Bot.Popups.State();
        }

        // Stream ids begin again at 1.
        void StartOver()
        {
            Store.SetState(TitleKey, Bot.Live.StreamId);
            rest = new BreakMemory { StreamId = Bot.Live.StreamId };
            Store.SetState(BreakKey, rest);
        }

        void OnLive()
        {
            if (rest.StreamId != Bot.Live.StreamId)
            {
                rest = new BreakMemory { StreamId = Bot.Live.StreamId };
                Store.SetState(BreakKey, rest);
            }
            // The title arrives a little after the stream does.
            Bot.Loop.After(TimeSpan.FromMinutes(1), CheckTitle);
            Plan();
        }

        internal void CheckTitle()
        {
            int id = Bot.Live.StreamId;
            string title = Bot.Live.Title;
            if (!Bot.Live.IsLive || title.Length == 0 || Store.GetState<int>(TitleKey) == id) return;
            Store.SetState(TitleKey, id);
            if (!Options.Nudges.SameTitle) return;
            StreamRecord last = Store.Streams.Query().Where(s => s.Id < id).OrderByDescending(s => s.Id).FirstOrDefault();
            if (last?.Segments.LastOrDefault()?.Title == title) Bot.Popups.NudgeWith("nudgeSameTitle", "title", title);
        }

        DateTime InfoSinceUtc => Later(Bot.Live.InfoChangedUtc, Bot.Live.Stream.StartUtc);
        DateTime WithoutBreakSinceUtc => rest.LastBreakUtc ?? Bot.Live.Stream.StartUtc;

        void Plan()
        {
            staleTimer?.Cancel();
            breakTimer?.Cancel();
            if (!Bot.Live.IsLive) return;
            NudgeOptions options = Options.Nudges;
            if (options.StaleInfo && staleHandledUtc != InfoSinceUtc)
                staleTimer = Bot.Loop.At(InfoSinceUtc.AddHours(options.StaleHours), OnStale);
            if (options.Break)
            {
                DateTime due = WithoutBreakSinceUtc.AddMinutes(options.BreakAfterMinutes);
                if (rest.NudgedUtc is DateTime nudged) due = Later(due, nudged.AddMinutes(options.BreakRepeatMinutes));
                breakTimer = Bot.Loop.At(due, OnBreakDue);
            }
        }

        void OnStale()
        {
            staleHandledUtc = InfoSinceUtc;
            // Both stay empty while only YouTube is connected.
            if (Bot.Live.Title.Length == 0 || Bot.Live.Category.Length == 0) return;
            Bot.Popups.NudgeWith("nudgeStale", "title", Bot.Live.Title, "game", Bot.Live.Category);
        }

        void OnBreakDue()
        {
            Bot.Popups.NudgeWith("nudgeBreak", "time", Words.Span(DateTime.UtcNow - WithoutBreakSinceUtc));
            rest.NudgedUtc = DateTime.UtcNow;
            Store.SetState(BreakKey, rest);
            Plan();
        }

        void OnBreak()
        {
            if (!Bot.Live.IsLive) return;
            rest.LastBreakUtc = DateTime.UtcNow;
            rest.NudgedUtc = null;
            Store.SetState(BreakKey, rest);
            Plan();
        }

        static DateTime Later(DateTime a, DateTime b) => a > b ? a : b;
    }
}
