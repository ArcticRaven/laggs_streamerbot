using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    // Made-up names and numbers for previews and test messages.
    static class Samples
    {
        public static readonly Dictionary<string, string> Values = new()
        {
            ["user"] = "Juniper",
            ["login"] = "juniper",
            ["target"] = "MossyMug",
            ["channel"] = "mossymug",
            ["recipient"] = "Clementine",
            ["streamer"] = "Laggieo",
            ["name"] = "discord",
            ["names"] = "Juniper, MossyMug and Clementine",
            ["game"] = "Art",
            ["title"] = "An example title",
            ["mode"] = "craft",
            ["modes"] = "craft, cowork, games",
            ["tags"] = "English, Example",
            ["question"] = "What next?",
            ["reward"] = "Say hi",
            ["scene"] = "Break",
            ["schedule"] = "!schedule",
            ["url"] = "https://clips.twitch.tv/CozyExample",
            ["input"] = "an unknown name",
            ["text"] = "an example text",
            ["tasks"] = "1. first task, 2. second task",
            ["list"] = "!discord, !schedule, !uptime",
            ["phase"] = "focus time",
            ["left"] = "12 minutes",
            ["time"] = "2 hours 5 minutes",
            ["uptime"] = "2 hours 5 minutes",
            ["since"] = "3 May 2026",
            ["followtime"] = "1 year 2 months",
            ["watchtime"] = "3 days 4 hours",
            ["filter"] = "Links",
            ["numbers"] = "26 streams, 1,204 messages",
            ["amount"] = "$5.00",
            ["bans"] = "0",
            ["bits"] = "300",
            ["count"] = "5",
            ["done"] = "3",
            ["focus"] = "9",
            ["length"] = "152",
            ["messages"] = "1,204",
            ["level"] = "Cozy Club",
            ["memberships"] = "5 memberships",
            ["minutes"] = "15",
            ["months"] = "7",
            ["duration"] = "7 months",
            ["number"] = "2",
            ["removed"] = "4",
            ["round"] = "2",
            ["rounds"] = "4",
            ["seconds"] = "90",
            ["streams"] = "26",
            ["timeouts"] = "1",
            ["viewers"] = "18",
            ["warnings"] = "2"
        };

        static readonly string[] Pairs = Values.SelectMany(v => new[] { v.Key, v.Value }).ToArray();

        public static string Fill(string template) => Wording.Fill(template, Pairs);
    }
}
