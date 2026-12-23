using System;
using System.Collections.Generic;
using System.Linq;
using LiteDB;

namespace CozyBot
{
    public sealed class TimedReminder
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public bool On { get; set; } = true;
        public List<string> Variants { get; set; } = new();
        public int EveryMinutes { get; set; } = 30;
        public int MinChatLines { get; set; }
        // Empty means every type of stream.
        public List<string> Types { get; set; } = new();
        public DateTime LastSentUtc { get; set; }

        [BsonIgnore, Newtonsoft.Json.JsonIgnore] public long LinesWhenSent { get; set; }
    }

    // Lines she wrote herself, repeated while she is live.
    public sealed class TimedReminders : Module
    {
        const int MaxLength = 450;
        static readonly TimeSpan BetweenTwo = TimeSpan.FromMinutes(1);

        List<TimedReminder> reminders;
        Loop.Timer timer;
        long lines;
        DateTime lastSentUtc;
        // A reminder that is due but waits for more chat goes out at this line count.
        long wakeAtLine = long.MaxValue;

        public TimedReminders(Bot bot) : base(bot) { }

        ILiteCollection<TimedReminder> Rows => Store.Of<TimedReminder>("reminders_timed");

        public override void Start()
        {
            reminders = Rows.FindAll().ToList();
            Bot.Heard += m => { if (++lines >= wakeAtLine) Check(); };
            Bot.Live.Started += Check;
            Bot.Live.Ended += Check;
            Bot.Live.InfoChanged += Check;
            Bot.Hooks.Signaled += name => { if (name == "focusBreak" || name == "focusPause" || name == "focusEnd") Check(); };
            Bot.Settings.Watch("focus.pauseReminders", Check);
            Bot.Hooks.TypeRenamed += FollowType;

            Bot.Web.Get("reminders", r => State());
            Bot.Web.Post("reminders/save", r => SaveFromPanel(r.Data.ToObject<TimedReminder>(Json.Serializer)));
            Bot.Web.Post("reminders/delete", r =>
            {
                TimedReminder old = ById((int)r.Data["id"]);
                Drop(old.Id);
                Bot.Undo.Push("reminder", () => Put(old));
                return State();
            });
        }

        void FollowType(string from, string to)
        {
            foreach (TimedReminder reminder in reminders.Where(r => r.Types.Contains(from)))
            {
                reminder.Types = reminder.Types.Select(t => t == from ? to : t).ToList();
                Rows.Update(reminder);
            }
            Changed();
        }

        object State() => reminders.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);

        TimedReminder ById(int id) => reminders.Find(r => r.Id == id) ?? throw new InvalidValueException("That reminder is gone.");

        object SaveFromPanel(TimedReminder fresh)
        {
            fresh.Name = (fresh.Name ?? "").Trim();
            fresh.Variants = (fresh.Variants ?? new List<string>()).Select(v => v.Trim()).Where(v => v.Length > 0).ToList();
            fresh.Types ??= new List<string>();
            if (fresh.Name.Length == 0) throw new InvalidValueException("Give the reminder a name.");
            if (fresh.Variants.Any(Wording.StartsCommand)) throw new InvalidValueException("A message can’t start with / or a dot.");
            if (fresh.Variants.Any(v => v.Length > MaxLength)) throw new InvalidValueException($"Keep each text under {MaxLength} characters.");
            if (fresh.EveryMinutes < 5 || fresh.EveryMinutes > 240) throw new InvalidValueException("Use a number from 5 to 240 minutes.");
            if (fresh.MinChatLines < 0 || fresh.MinChatLines > 1000) throw new InvalidValueException("Use a number from 0 to 1000 chat lines.");

            TimedReminder old = fresh.Id == 0 ? null : ById(fresh.Id);
            fresh.LastSentUtc = old?.LastSentUtc ?? DateTime.UtcNow;
            fresh.LinesWhenSent = old?.LinesWhenSent ?? lines;
            Put(fresh);
            Bot.Undo.Push("reminder", () =>
            {
                if (old == null) { Drop(fresh.Id); return; }
                old.LastSentUtc = fresh.LastSentUtc;
                old.LinesWhenSent = fresh.LinesWhenSent;
                Put(old);
            });
            return State();
        }

        internal void Put(TimedReminder reminder)
        {
            if (reminder.Id == 0) Rows.Insert(reminder); else Rows.Upsert(reminder);
            reminders.RemoveAll(r => r.Id == reminder.Id);
            reminders.Add(reminder);
            Changed();
        }

        void Drop(int id)
        {
            Rows.Delete(id);
            reminders.RemoveAll(r => r.Id == id);
            Changed();
        }

        void Changed()
        {
            Check();
            Bot.Web.Push("reminders", State());
        }

        // Sends what is due, one a minute at most, and works out when to look again.
        void Check()
        {
            timer?.Cancel();
            timer = null;
            wakeAtLine = long.MaxValue;
            if (!Bot.Live.IsLive || reminders.Count == 0) return;

            DateTime now = DateTime.UtcNow, next = DateTime.MaxValue;
            bool focusing = Options.Focus.PauseReminders && Store.GetState<FocusState>(FocusState.Key)?.Working == true;
            foreach (TimedReminder reminder in reminders.Where(Applies))
            {
                DateTime due = Later(reminder.LastSentUtc, Bot.Live.Stream.StartUtc).AddMinutes(reminder.EveryMinutes);
                due = Later(due, lastSentUtc + BetweenTwo);
                long line = reminder.LinesWhenSent + reminder.MinChatLines;
                if (due > now) next = Earlier(next, due);
                else if (focusing) continue;
                else if (lines < line) wakeAtLine = Math.Min(wakeAtLine, line);
                else
                {
                    Send(reminder, now);
                    next = now + BetweenTwo;
                    break;
                }
            }
            if (next < DateTime.MaxValue) timer = Bot.Loop.At(next, Check);
        }

        bool Applies(TimedReminder reminder) =>
            reminder.On && reminder.Variants.Count > 0 && (reminder.Types.Count == 0 || reminder.Types.Contains(Bot.Live.Type));

        void Send(TimedReminder reminder, DateTime now)
        {
            reminder.LastSentUtc = lastSentUtc = now;
            reminder.LinesWhenSent = lines;
            Rows.Update(reminder);
            Chat.Send(Platform.Twitch, Bot.Wording.PickFrom("reminder/" + reminder.Id, reminder.Variants), Voice.Automatic);
        }

        static DateTime Later(DateTime a, DateTime b) => a > b ? a : b;
        static DateTime Earlier(DateTime a, DateTime b) => a < b ? a : b;
    }
}
