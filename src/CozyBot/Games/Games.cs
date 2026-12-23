using System.Linq;

namespace CozyBot
{
    // Lists the installed games for the panel.
    public sealed class Games : Module
    {
        public Games(Bot bot) : base(bot) { }

        public override void Start() => Bot.Web.Get("games", _ => State());

        public object State() => Bot.Modules.OfType<GameModule>().Select(g => new { g.Name, g.Description, g.Commands, g.Page });
    }
}
