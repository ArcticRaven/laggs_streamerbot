using System;

namespace CozyBot
{
    // Finds the account behind a name someone typed: people seen before first, then Twitch.
    static class PersonFinder
    {
        public static void Find(Bot bot, Call call, string typed, Action<string, string, string> found)
        {
            string login = Viewers.CleanLogin(typed);
            Viewer known = login.Length == 0 ? null : bot.Viewers.FindByLogin(login);
            if (known != null && known.Platform == Platform.Twitch) { found(known.Key, known.Login, known.Name); return; }
            if (login.Length == 0) { call.Reply("moderationNoName", "command", call.Name); return; }
            call.WithPerson(bot, login, person => found(Viewer.KeyFor(Platform.Twitch, person.Id), person.Login, person.Name));
        }
    }
}
