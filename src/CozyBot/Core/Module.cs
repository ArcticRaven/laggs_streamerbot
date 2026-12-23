namespace CozyBot
{
    // Everything here runs on the bot's loop thread.
    public abstract class Module
    {
        protected Module(Bot bot) => Bot = bot;

        protected Bot Bot { get; }
        protected Options Options => Bot.Options;
        protected Store Store => Bot.Store;
        protected Chat Chat => Bot.Chat;

        public abstract void Start();

        public virtual void Stop() { }
    }
}
