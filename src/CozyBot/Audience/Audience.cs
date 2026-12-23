namespace CozyBot
{
    // The parts share one attendance list. The recorder is first, so the others see up-to-date viewers.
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
