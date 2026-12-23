namespace CozyBot
{
    // The recorder goes first because the others read what it updates.
    public sealed class Audience : Module
    {
        readonly Module[] parts;

        public Audience(Bot bot) : base(bot)
        {
            var attendees = new Attendees(bot);
            var history = new History(bot, attendees);
            parts = new Module[]
            {
                new Recorder(bot, attendees),
                new Welcomes(bot),
                new Thanks(bot),
                new Lifetime(bot, history),
                new PeopleList(bot, attendees, history)
            };
        }

        public override void Start()
        {
            foreach (Module part in parts) part.Start();
        }

        public override void Stop()
        {
            foreach (Module part in parts) part.Stop();
        }
    }
}
