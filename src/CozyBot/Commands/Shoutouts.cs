using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.bot.Common.Events;

namespace CozyBot
{
    // Twitch allows its own shoutout once every 2 minutes and the same channel once an hour, only while live.
    public sealed class Shoutouts : Module
    {
        static readonly TimeSpan Gap = TimeSpan.FromSeconds(125);
        static readonly TimeSpan SameChannelGap = TimeSpan.FromMinutes(61);
        static readonly TimeSpan Patience = TimeSpan.FromMinutes(30);

        sealed class Waiting
        {
            public string Login { get; set; }
            public DateTime QueuedUtc { get; set; }
        }

        sealed class Saved
        {
            public List<Waiting> Queue { get; set; } = new();
            public Dictionary<string, DateTime> SentUtc { get; set; } = new();
            public DateTime NextUtc { get; set; }
        }

        Saved state;
        Loop.Timer timer;

        public Shoutouts(Bot bot) : base(bot) { }

        public override void Start()
        {
            state = Store.GetState<Saved>("shoutouts") ?? new Saved();
            Bot.Hooks.QueueShoutout = Queue;
            Bot.Router.Add("so", "Mods and Editors", "Shouts out another streamer.", Roles.Mod | Roles.Editor, 0, 0, ShoutOut, "shoutout");
            Bot.Live.Started += SendNext;
            Bot.On(EventType.TwitchStreamOnline, e => SendNext());
            Bot.On(EventType.TwitchShoutoutCreated, e => Sent(e.Text("targetUserLogin")));
        }

        void ShoutOut(Call call)
        {
            string typed = call.Words.FirstOrDefault()?.TrimStart('@') ?? "";
            if (typed.Length == 0) { call.Reply("shoutoutHelp"); return; }
            call.WithPerson(Bot, typed, person =>
            {
                string key = Viewer.KeyFor(Platform.Twitch, person.Id);
                string[] values = Words.About(Bot.Viewers.Find(key), "target", person.Name, "channel", person.Login, "game", person.Game);
                Chat.Say(string.IsNullOrEmpty(person.Game) ? "shoutoutNoGame" : "shoutout", Voice.Tool, values);
                Bot.Live.Record("shoutout", key);
                Queue(person.Login);
            });
        }

        void Queue(string login)
        {
            login = Viewers.CleanLogin(login);
            if (login.Length == 0 || login == Bot.Twitch.Broadcaster?.Login || state.Queue.Any(w => w.Login == login)) return;
            state.Queue.Add(new Waiting { Login = login, QueuedUtc = DateTime.UtcNow });
            SendNext();
        }

        DateTime ReadyAt(Waiting waiting, DateTime now)
        {
            DateTime ready = state.NextUtc > now ? state.NextUtc : now;
            return state.SentUtc.TryGetValue(waiting.Login, out DateTime sent) && sent + SameChannelGap > ready ? sent + SameChannelGap : ready;
        }

        void SendNext()
        {
            timer?.Cancel();
            DateTime now = DateTime.UtcNow;
            state.Queue.RemoveAll(w => ReadyAt(w, now) > w.QueuedUtc + Patience);
            foreach (string old in state.SentUtc.Where(s => s.Value + SameChannelGap < now).Select(s => s.Key).ToList()) state.SentUtc.Remove(old);

            Waiting next = state.Queue.OrderBy(w => ReadyAt(w, now)).FirstOrDefault();
            if (next != null && Bot.Live.OnTwitch)
            {
                DateTime ready = ReadyAt(next, now);
                if (ready > now) timer = Bot.Loop.At(ready, SendNext);
                else Send(next, now);
            }
            Store.SetState("shoutouts", state);
        }

        void Send(Waiting next, DateTime now)
        {
            state.Queue.Remove(next);
            state.NextUtc = now + Gap;
            if (state.Queue.Count > 0) timer = Bot.Loop.At(state.NextUtc, SendNext);
            Bot.Loop.Background(() => Bot.Cph.TwitchSendShoutoutByLogin(next.Login), accepted =>
            {
                if (accepted) Sent(next.Login);
                else TryAgainLater(next);
            }, e =>
            {
                Bot.Log.Warn("Twitch's shoutout didn't go out: " + e.Message);
                TryAgainLater(next);
            });
        }

        // Also runs for shoutouts someone made by hand on Twitch.
        void Sent(string login)
        {
            DateTime now = DateTime.UtcNow;
            state.SentUtc[login] = now;
            state.NextUtc = now + Gap;
            SendNext();
        }

        void TryAgainLater(Waiting waiting)
        {
            state.Queue.Add(waiting);
            SendNext();
        }
    }
}
