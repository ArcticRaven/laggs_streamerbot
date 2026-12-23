using System;
using System.Collections.Generic;
using LiteDB;

namespace CozyBot
{
    // The base of every later game.
    public abstract class GameModule : Module
    {
        readonly List<string> commands = new();

        protected GameModule(Bot bot) : base(bot) { }

        public abstract string Name { get; }

        // One short sentence for the panel.
        public abstract string Description { get; }

        // The game's script in the panel's js/pages folder, without .js. Null when it has no page.
        public virtual string Page => null;

        // Starts the name of each of the game's collections. Letters only, and it can't change later.
        protected abstract string Prefix { get; }

        public IReadOnlyList<string> Commands => commands;

        protected ILiteCollection<T> Rows<T>(string name) => Store.Of<T>("game_" + Prefix + "_" + name);

        protected Command AddCommand(string name, string help, int cooldown, int userCooldown, Action<Call> run, params string[] aliases)
        {
            commands.Add(name);
            return Bot.Router.Add(name, "Everyone", help, Roles.Everyone, cooldown, userCooldown, run, aliases);
        }
    }
}
