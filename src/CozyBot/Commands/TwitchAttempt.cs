using System;
using System.Collections.Generic;

namespace CozyBot
{
    static class TwitchAttempt
    {
        // Runs a Twitch call off the loop. False, null or an exception is told to the person who asked.
        public static void Try<T>(this Call call, Bot bot, Func<T> work, Action<T> done, string refused = "refused") =>
            bot.Loop.Background(work, result =>
            {
                if (EqualityComparer<T>.Default.Equals(result, default)) call.Reply(refused);
                else done(result);
            }, e =>
            {
                bot.Log.Warn($"!{call.Name} didn't work: {e.Message}");
                call.Reply(refused);
            });

        public static void WithPerson(this Call call, Bot bot, string typed, Action<Person> found) =>
            bot.Loop.Background(() => bot.Twitch.FindPerson(typed), person =>
            {
                if (person == null) call.Reply("unknownPerson", "input", typed);
                else found(person);
            }, e =>
            {
                bot.Log.Warn($"!{call.Name} couldn't look someone up: {e.Message}");
                call.Reply("refused");
            });
    }
}
