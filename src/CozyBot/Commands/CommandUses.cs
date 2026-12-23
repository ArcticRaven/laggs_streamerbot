using System;
using System.Collections.Generic;

namespace CozyBot
{
    // How often each command was used this month, for the panel.
    public sealed class CommandUses : Module
    {
        sealed class Tally
        {
            public string Month { get; set; } = "";
            public Dictionary<string, int> Counts { get; set; } = new();
        }

        Tally tally;
        bool unsaved;

        public CommandUses(Bot bot) : base(bot) { }

        static string ThisMonth => DateTime.Now.ToString("yyyy-MM");

        public override void Start()
        {
            tally = Store.GetState<Tally>("commandUses") ?? new Tally();
            Bot.Started += CountBuiltIns;
            Bot.Web.Get("commands/uses", r => { StartMonth(); return tally; });
        }

        public override void Stop() => Save();

        // The router has no signal for a command that ran, so each one is wrapped once all are registered.
        void CountBuiltIns()
        {
            foreach (Command command in Bot.Router.All)
            {
                Action<Call> run = command.Run;
                string name = command.Name;
                command.Run = call => { Count(name); run(call); };
            }
        }

        public void Count(string name)
        {
            StartMonth();
            tally.Counts.TryGetValue(name, out int count);
            tally.Counts[name] = count + 1;
            if (unsaved) return;
            unsaved = true;
            Bot.Loop.After(TimeSpan.FromMinutes(1), Save);
        }

        void StartMonth()
        {
            if (tally.Month != ThisMonth) tally = new Tally { Month = ThisMonth };
        }

        void Save()
        {
            if (!unsaved) return;
            unsaved = false;
            Store.SetState("commandUses", tally);
        }
    }
}
