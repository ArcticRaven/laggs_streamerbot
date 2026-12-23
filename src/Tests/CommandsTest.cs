using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface;
using Streamer.bot.Plugin.Interface.Model;
using Xunit;

namespace CozyBot.Tests
{
    public class CommandsTest
    {
        [Fact]
        public void Stream_info_text_commands_and_shoutouts_work_from_chat()
        {
            using var test = new TestBot(Prepare, b => new CommandUses(b), b => new TextCommands(b), b => new EverydayCommands(b),
                b => new TeamCommands(b), b => new StreamInfo(b), b => new Shoutouts(b));
            Bot bot = test.Bot;
            List<object[]> Sent(string name) => test.Streamerbot.Calls.Where(c => c.Name == name).Select(c => c.Args).ToList();
            test.On(() => bot.Live.SetInfo("Knitting", "Art", "509660", new List<string> { "cozy" }));

            test.Say("Ana", "!title");
            Assert.Equal("Current title: Knitting", test.Said.Last());
            test.Say("Ana", "!title mine now");
            Assert.Empty(Sent("SetChannelTitle"));

            test.Say("Laggieo", "!editor add @Edie", 4);
            Assert.StartsWith("Edie is now an Editor", test.Said.Last());
            test.On(() => bot.Settings.Set("setups", new Newtonsoft.Json.Linq.JArray(
                Newtonsoft.Json.Linq.JObject.Parse("{name:'games',title:'Game night',category:'Some Game',tags:['fun'],type:'Games'}"))));
            test.Say("Edie", "!title Socks");
            test.Say("Edie", "!mode GAMES");
            Assert.Equal("Switched to games. Changed your mind? !undo", test.Said.Last());
            Assert.Equal("Some Game/Games", bot.Live.Category + "/" + bot.Live.Type);
            test.Say("Edie", "!undo");
            Assert.Equal("Put back: “Socks” in Art.", test.Said.Last());
            Assert.Equal("cozy/", bot.Live.Tags.Single() + "/" + bot.Live.Type);
            test.Say("Edie", "!undo");
            Assert.Equal("Knitting", bot.Live.Title);
            test.Say("Edie", "!undo");
            Assert.Equal("There’s nothing to undo.", test.Said.Last());

            test.Streamerbot.Answers["SetChannelTitle"] = _ => false;
            test.Say("Edie", "!title Nope");
            Assert.StartsWith("That didn’t work", test.Said.Last());
            Assert.Equal("Knitting", bot.Live.Title);

            test.Say("Mo", "!addcom hug {user} hugs {target}, number {count}", 3);
            test.Say("Ana", "!hug @Ben");
            Assert.Equal("Ana hugs Ben, number 1", test.Said.Last());
            test.Say("Mo", "!hug https://bad.example", 3);
            Assert.Equal("Mo hugs Mo, number 2", test.Said.Last());
            test.Say("Mo", "!addcom title nope", 3);
            Assert.Equal("!title is already in use.", test.Said.Last());

            test.Say("Mo", "!addcom youtube Videos live at example.com", 3);
            test.Say("Ana", "!help");
            Assert.Contains("!youtube", test.Said.Last());
            Assert.Contains("!hug", test.Said.Last());
            Assert.DoesNotContain("!discord", test.Said.Last());
            Assert.DoesNotContain("!addcom", test.Said.Last());

            test.Say("Mo", "!so @Ben", 3);
            test.Say("Mo", "!so Cleo", 3);
            test.Say("Mo", "!so nobody", 3);
            Assert.Equal("I don’t know anyone called nobody.", test.Said.Last());
            Assert.Empty(Sent("TwitchSendShoutoutByLogin"));
            test.GoLive();
            Assert.Equal("ben", (string)Assert.Single(Sent("TwitchSendShoutoutByLogin"))[0]);

            test.Fire(EventType.YouTubeBroadcastStarted);
            int said = test.Said.Count;
            test.Say("Mo", "!youtube", 3);
            Assert.Equal(said, test.Said.Count);
        }

        static void Prepare(FakeStreamerBot streamerbot)
        {
            streamerbot.Answers["SetChannelTitle"] = _ => true;
            streamerbot.Answers["TwitchSetChannelTags"] = _ => true;
            streamerbot.Answers["SetChannelGameById"] = _ => true;
            streamerbot.Answers["SetChannelGame"] = args => new GameInfo { Id = "490744", Name = (string)args[0] };
            streamerbot.Answers["TwitchSendShoutoutByLogin"] = _ => true;
            streamerbot.Answers["TwitchGetExtendedUserInfoByLogin"] = args =>
            {
                string login = (string)args[0];
                return login == "nobody" ? null : new TwitchUserInfoEx
                {
                    UserId = "id-" + login, UserLogin = login, UserName = char.ToUpper(login[0]) + login.Substring(1), Game = "Art"
                };
            };
        }
    }
}
