namespace CozyBot
{
    // Modules are created in the order of Modules.cs and live as long as the bot.
    // Everything here runs on the bot's loop thread.
    public abstract class Module
    {
        protected Module(Bot bot) => Bot = bot;

        protected Bot Bot { get; }
        protected Options Options => Bot.Options;
        protected Store Store => Bot.Store;
        protected Chat Chat => Bot.Chat;

        // Subscribe to events, register commands and routes, start timers.
        public abstract void Start();

        // Save anything still in memory.
        public virtual void Stop() { }
    }
}
