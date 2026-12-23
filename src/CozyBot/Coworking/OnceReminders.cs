using System;
using LiteDB;

namespace CozyBot
{
    public sealed class OnceReminder
    {
        public int Id { get; set; }
        public DateTime DueUtc { get; set; }
        public string By { get; set; }
        public string Text { get; set; }
        // 0 when asked while offline.
        public int StreamId { get; set; }
    }

    // !remind
    public sealed class OnceReminders : Module
    {
        const int MaxWaiting = 10;
        const int MaxLength = 200;
        // After a restart the bot needs a moment to learn whether she is still live.
        static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(15);
        static readonly TimeSpan TrayFullRetry = TimeSpan.FromMinutes(5);

        public OnceReminders(Bot bot) : base(bot) { }

        ILiteCollection<OnceReminder> Rows => Store.Of<OnceReminder>("reminders_once");

        public override void Start()
        {
            DateTime settled = DateTime.UtcNow + SettleTime;
            foreach (OnceReminder reminder in Rows.FindAll())
                Bot.Loop.At(reminder.DueUtc > settled ? reminder.DueUtc : settled, () => Deliver(reminder));

            Bot.Router.Add("remind", "Mods and Editors", "Posts a text in chat after some minutes.", Roles.Mod | Roles.Editor, 0, 0, OnRemind);
        }

        void OnRemind(Call call)
        {
            string[] parts = call.Input.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            string text = parts.Length > 1 ? parts[1].Trim() : "";
            if (text.Length == 0 || text.Length > MaxLength || !int.TryParse(parts[0], out int minutes) || minutes < 1 || minutes > 240)
            {
                call.Reply("remindHelp");
                return;
            }
            if (Rows.Count() >= MaxWaiting) { call.Reply("remindFull"); return; }

            var reminder = new OnceReminder
            {
                DueUtc = DateTime.UtcNow.AddMinutes(minutes), By = call.Message.Name, Text = text, StreamId = Bot.Live.StreamId
            };
            Rows.Insert(reminder);
            Bot.Loop.At(reminder.DueUtc, () => Deliver(reminder));
            call.Reply("remindSet", Words.About(Bot.Viewers.Find(call.Message.ViewerKey), "user", call.Message.Name, "minutes", minutes.ToString()));
        }

        internal void Deliver(OnceReminder reminder)
        {
            bool streamEnded = reminder.StreamId != 0 && reminder.StreamId != Bot.Live.StreamId;
            if (!streamEnded) Chat.Say("remindDue", Voice.Tool, "user", reminder.By, "text", reminder.Text);
            else if (Bot.Wording.Pick("remindCard", Platform.Twitch, "user", reminder.By, "text", reminder.Text) is string card && !Bot.Popups.Note(card))
            {
                Bot.Loop.After(TrayFullRetry, () => Deliver(reminder));
                return;
            }
            Rows.Delete(reminder.Id);
        }
    }
}
