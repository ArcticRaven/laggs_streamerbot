using System.Collections.Generic;

namespace CozyBot
{
    static class Modules
    {
        // Audience is first: a stream's totals must exist before anything else reacts to its end.
        public static IEnumerable<Module> Create(Bot bot) => new Module[]
        {
            new Audience(bot),
            new Moderator(bot),
            new ModRecord(bot),
            new CommandUses(bot),
            new TextCommands(bot),
            new EverydayCommands(bot),
            new TeamCommands(bot),
            new StreamInfo(bot),
            new Shoutouts(bot),
            new FocusTimer(bot),
            new HerTasks(bot),
            new TimedReminders(bot),
            new OnceReminders(bot),
            new AdBreaks(bot),
            new Nudges(bot),
            new MicCheck(bot),
            new MessagesToHer(bot),
            new EmergencyStop(bot),
            new Alerts(bot),
            new Redeems(bot),
            new Scenes(bot),
            new YouTube(bot),
            new StatsPage(bot),
            new Updater(bot),
            new Backups(bot),
            new Upkeep(bot),
            new SetupCheck(bot),
            new PanelApi(bot),
            new Games(bot)
        };
    }
}
