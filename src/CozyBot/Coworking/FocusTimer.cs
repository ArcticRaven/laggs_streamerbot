using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace CozyBot
{
    public sealed class FocusTimer : Module
    {
        const string JoinedKey = "focusJoined";
        // After a restart the bot needs a moment to learn whether she is still live.
        static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(15);
        static readonly TimeSpan ShortDrop = TimeSpan.FromMinutes(10);

        FocusState state;
        Dictionary<string, Joiner> joined;
        Loop.Timer timer;
        DateTime offlineSinceUtc = DateTime.UtcNow;

        public FocusTimer(Bot bot) : base(bot) { }

        string Streamer => Bot.Twitch.Broadcaster?.Name ?? "Laggieo";

        public override void Start()
        {
            state = Store.GetState<FocusState>(FocusState.Key) ?? new FocusState();
            Bot.Hooks.Forgotten += OnForgotten;
            joined = Store.GetState<Dictionary<string, Joiner>>(JoinedKey) ?? new Dictionary<string, Joiner>();
            if (state.Phase != FocusPhase.None && !state.Paused)
            {
                DateTime settled = DateTime.UtcNow + SettleTime;
                timer = Bot.Loop.At(state.PhaseEndsUtc > settled ? state.PhaseEndsUtc : settled, PhaseOver);
            }
            Bot.Live.Started += DropOldTimer;
            Bot.Live.Ended += () => offlineSinceUtc = DateTime.UtcNow;
            Bot.Hooks.StartBreak = StartBreak;
            AddCommands();
            AddRoutes();
        }

        // Quietly, because the end belongs to an earlier stream. A short drop or a restart keeps the stream's id.
        void DropOldTimer()
        {
            if (state.StreamId == 0 || state.StreamId == Bot.Live.StreamId) return;
            state = new FocusState();
            Keep();
        }

        void AddCommands()
        {
            const Roles crew = Roles.Mod | Roles.Editor;
            Router router = Bot.Router;
            router.Add("focus", "Mods and Editors", "Starts the focus timer. Work minutes, break minutes and rounds are optional.", crew, 0, 0, OnFocus);
            router.Add("pause", "Mods and Editors", "Pauses the focus timer.", crew, 0, 0, c => Answer(c, Pause(Voice.Tool)));
            router.Add("resume", "Mods and Editors", "Continues a paused focus timer.", crew, 0, 0, c => Answer(c, Resume(Voice.Tool)));
            router.Add("stopfocus", "Mods and Editors", "Ends the focus timer.", crew, 0, 0, c => Answer(c, StopTimer(Voice.Tool)));
            router.Add("timer", "Everyone", "Shows the phase, time left and round.", Roles.Everyone, 10, 30, OnTimer).YouTube = true;
            router.Add("join", "Everyone", "Pings you when a break or focus time starts.", Roles.Everyone, 0, 10, OnJoin).YouTube = true;
            router.Add("leave", "Everyone", "Stops the focus timer pings.", Roles.Everyone, 0, 10, OnLeave).YouTube = true;
            router.Add("cowork", "Everyone", "Explains the timer, her list and !join.", Roles.Everyone, 30, 60,
                c => c.Reply("focusCowork", "streamer", Streamer)).YouTube = true;
        }

        void AddRoutes()
        {
            Bot.Web.Get("focus", r => State());
            Bot.Web.Post("focus/start", r =>
            {
                JObject data = r.Data;
                return Panel(Begin((int?)data["work"] ?? Options.Focus.WorkMinutes, (int?)data["break"] ?? Options.Focus.BreakMinutes,
                    (int?)data["rounds"] ?? Options.Focus.Rounds, Voice.Automatic));
            });
            Bot.Web.Post("focus/pause", r => Panel(Pause(Voice.Automatic)));
            Bot.Web.Post("focus/resume", r => Panel(Resume(Voice.Automatic)));
            Bot.Web.Post("focus/stop", r => Panel(StopTimer(Voice.Automatic)));
        }

        static void Answer(Call call, string refusal)
        {
            if (refusal != null) call.Reply(refusal);
        }

        object Panel(string refusal) => refusal == null
            ? State()
            : throw new InvalidValueException(Bot.Wording.Pick(refusal, Platform.Twitch) ?? "The timer can’t do that right now.");

        object State() => new
        {
            state.Phase,
            state.Paused,
            state.Round,
            state.Rounds,
            state.WorkMinutes,
            state.BreakMinutes,
            endsUtc = state.Phase == FocusPhase.None || state.Paused ? (DateTime?)null : state.PhaseEndsUtc,
            secondsLeft = state.Phase == FocusPhase.None ? 0 : Math.Max(0, (int)state.Left.TotalSeconds),
            joined = joined.Count
        };

        void OnFocus(Call call)
        {
            FocusOptions usual = Options.Focus;
            int[] numbers = { usual.WorkMinutes, usual.BreakMinutes, usual.Rounds };
            string[] words = call.Words;
            for (int i = 0; i < words.Length; i++)
            {
                if (i < numbers.Length && int.TryParse(words[i], out numbers[i])) continue;
                call.Reply("focusHelp");
                return;
            }
            Answer(call, Begin(numbers[0], numbers[1], numbers[2], Voice.Tool));
        }

        // These return the message key of a refusal, or null when it worked.
        string Begin(int work, int rest, int rounds, Voice voice)
        {
            if (state.Phase != FocusPhase.None) return "focusAlready";
            if (work < 5 || work > 180 || rest < 1 || rest > 60 || rounds < 0 || rounds > 12) return "focusHelp";
            state = new FocusState
            {
                Phase = FocusPhase.Work, Round = 1, Rounds = rounds, WorkMinutes = work, BreakMinutes = rest,
                PhaseEndsUtc = DateTime.UtcNow.AddMinutes(work)
            };
            Announce(voice);
            return null;
        }

        string Pause(Voice voice)
        {
            if (state.Phase == FocusPhase.None) return "focusNone";
            if (state.Paused) return "focusAlreadyPaused";
            state.PausedSeconds = Math.Max(1, (int)Math.Ceiling(state.Left.TotalSeconds));
            Keep();
            Chat.Say("focusPaused", voice);
            Bot.Hooks.Signal("focusPause");
            return null;
        }

        string Resume(Voice voice)
        {
            if (state.Phase == FocusPhase.None) return "focusNone";
            if (!state.Paused) return "focusNotPaused";
            state.PhaseEndsUtc = DateTime.UtcNow + state.Left;
            state.PausedSeconds = null;
            Keep();
            Chat.Say("focusResumed", voice);
            return null;
        }

        string StopTimer(Voice voice)
        {
            if (state.Phase == FocusPhase.None) return "focusNone";
            Chat.Say("focusStopped", voice);
            End();
            return null;
        }

        void StartBreak()
        {
            if (state.Phase == FocusPhase.Break) return;
            if (state.Phase == FocusPhase.Work) CountSessions();
            else state = new FocusState { Round = 1, Rounds = 1, BreakMinutes = Options.Focus.BreakMinutes };
            state.Phase = FocusPhase.Break;
            state.PausedSeconds = null;
            state.PhaseEndsUtc = DateTime.UtcNow.AddMinutes(state.BreakMinutes);
            Announce(Voice.Automatic);
        }

        // Lets the test skip ahead.
        internal void Rewind(TimeSpan time) => state.PhaseEndsUtc -= time;

        // Phases that passed while the bot or the PC was off are skipped, and only the current one is announced.
        internal void PhaseOver()
        {
            DateTime now = DateTime.UtcNow;
            bool streamOver = state.StreamId != 0 && !Bot.Live.IsLive && now - offlineSinceUtc > ShortDrop;
            bool longGone = now - state.PhaseEndsUtc > TimeSpan.FromMinutes(state.WorkMinutes + state.BreakMinutes);
            if (streamOver || longGone) { End(); return; }

            if (state.Phase == FocusPhase.Work) CountSessions();
            bool finished;
            do finished = !Advance(); while (!finished && state.PhaseEndsUtc <= now);
            if (finished) Finish();
            else Announce(Voice.Automatic);
        }

        // False when there is nothing after this phase.
        bool Advance()
        {
            if (state.LastRound) return false;
            bool toBreak = state.Phase == FocusPhase.Work;
            state.Phase = toBreak ? FocusPhase.Break : FocusPhase.Work;
            if (!toBreak) state.Round++;
            state.PhaseEndsUtc = state.PhaseEndsUtc.AddMinutes(toBreak ? state.BreakMinutes : state.WorkMinutes);
            return true;
        }

        void Announce(Voice voice)
        {
            Keep();
            bool work = state.Phase == FocusPhase.Work;
            Bot.Live.Record(work ? "focus_work" : "focus_break", null, state.Round);
            int minutes = Math.Max(1, (int)Math.Ceiling(state.Left.TotalMinutes));
            Chat.Say(work ? "focusWork" : "focusBreak", voice, "minutes", minutes.ToString(), "round", RoundText());
            Ping(work ? "focusPingWork" : "focusPingBreak");
            Bot.Hooks.Signal(work ? "focusWork" : "focusBreak");
        }

        string RoundText() => state.SingleBreak ? null : state.Round.ToString();

        void Finish()
        {
            string key = state.SingleBreak ? "focusBreakOver" : state.Rounds == 1 ? "focusDoneOne" : "focusDone";
            Chat.Say(key, Voice.Automatic, "rounds", state.Rounds.ToString());
            End();
        }

        void End()
        {
            state.Phase = FocusPhase.None;
            state.PausedSeconds = null;
            Keep();
            Bot.Live.Record("focus_end");
            Bot.Hooks.Signal("focusEnd");
        }

        void Keep()
        {
            if (Bot.Live.IsLive) state.StreamId = Bot.Live.StreamId;
            Store.SetState(FocusState.Key, state);
            timer?.Cancel();
            timer = state.Phase == FocusPhase.None || state.Paused ? null : Bot.Loop.At(state.PhaseEndsUtc, PhaseOver);
            Bot.Web.Push("focus", State());
        }

        // Timers run while offline are for trying things out and count for nobody.
        void CountSessions()
        {
            if (!Bot.Live.IsLive) return;
            foreach (string key in joined.Keys.Where(Bot.Present.Contains))
            {
                Viewer viewer = Bot.Viewers.Find(key);
                if (viewer?.Counted != true) continue;
                viewer.FocusSessions++;
                Bot.Viewers.Changed(viewer);
            }
        }

        void Ping(string key)
        {
            if (!Options.Focus.PingJoined) return;
            PingOn(Platform.Twitch, key, 400);
            PingOn(Platform.YouTube, key, 150);
        }

        void PingOn(Platform platform, string key, int room)
        {
            string prefix = Viewer.KeyFor(platform, "");
            var names = new StringBuilder();
            foreach (KeyValuePair<string, Joiner> person in joined)
            {
                if (!person.Key.StartsWith(prefix, StringComparison.Ordinal) || !Bot.Present.Contains(person.Key)) continue;
                if (names.Length + person.Value.Name.Length + 2 > room) break;
                names.Append(names.Length > 0 ? " @" : "@").Append(person.Value.Name);
            }
            if (names.Length > 0) Chat.SayOn(platform, key, Voice.Automatic, "names", names.ToString());
        }

        void OnForgotten(string viewerKey)
        {
            if (joined.Remove(viewerKey)) SaveJoined();
        }

        void SaveJoined()
        {
            Store.SetState(JoinedKey, joined);
            Bot.Web.Push("focus", State());
        }

        void OnTimer(Call call)
        {
            if (state.Phase == FocusPhase.None) { call.Reply("focusNone"); return; }
            string text = Bot.Wording.Pick(state.Paused ? "focusStatusPaused" : "focusStatus", call.Message.Platform,
                "phase", state.Phase == FocusPhase.Work ? "focus time" : "break", "left", Words.Span(state.Left), "round", RoundText());
            if (text != null) Chat.ReplyText(call.Message, char.ToUpperInvariant(text[0]) + text.Substring(1));
        }

        void OnJoin(Call call)
        {
            ChatMessage message = call.Message;
            if (joined.ContainsKey(message.ViewerKey)) return;
            Viewer viewer = Bot.Viewers.See(message.ViewerKey, message.Login, message.Name);
            joined[message.ViewerKey] = new Joiner { Name = message.Name, Utc = DateTime.UtcNow };
            SaveJoined();
            call.Reply("focusJoined", Words.About(viewer, "user", message.Name));
        }

        void OnLeave(Call call)
        {
            ChatMessage message = call.Message;
            if (!joined.Remove(message.ViewerKey)) return;
            SaveJoined();
            call.Reply("focusLeft", Words.About(Bot.Viewers.Find(message.ViewerKey), "user", message.Name));
        }
    }
}
