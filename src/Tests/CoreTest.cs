using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CozyBot.Tests
{
    public class CoreTest
    {
        [Fact]
        public void Commands_follow_roles_and_cooldowns_and_settings_survive_a_restart()
        {
            var ran = new List<string>();
            using var test = new TestBot(b => new Sample(b, ran));

            test.Say("Ana", "!hello there");
            test.Say("Ana", "!hello again");
            test.Say("Mo", "!HI", 3);
            test.Say("Ana", "!modsonly");
            Assert.Equal(new[] { "Ana:there", "Mo:" }, ran);

            test.On(() => test.Bot.Settings.Set("commands.hello.cooldown", 5));
            Assert.Throws<InvalidValueException>(() => test.On(() => test.Bot.Settings.Set("commands.hello.cooldown", -1)));
            Assert.Equal(5, (int)JObject.Parse(File.ReadAllText(Path.Combine(test.Root, "data", "settings.json")))["commands"]["hello"]["cooldown"]);
            test.On(() => test.Bot.Undo.Step());
            Assert.Equal(30, test.Bot.Options.Commands["hello"].Cooldown);

            // One value that no longer fits must not cost her the others.
            string worn = Path.Combine(test.Root, "worn.json");
            File.WriteAllText(worn, "{general:{pollSeconds:9999,attendMinutes:7}}");
            var settings = new Settings(worn, new Undo());
            settings.Load();
            Assert.Equal((120, 7), (settings.Options.General.PollSeconds, settings.Options.General.AttendMinutes));

            Assert.Equal("Hi {b}, 3", Wording.Fill("Hi {a}, {n}", "a", "{b}", "n", "3"));
        }

        sealed class Sample : Module
        {
            readonly List<string> ran;
            public Sample(Bot bot, List<string> ran) : base(bot) => this.ran = ran;

            public override void Start()
            {
                Bot.Router.Add("hello", "Test", "", Roles.Everyone, 30, 0, c => ran.Add(c.Message.Name + ":" + c.Input), "hi");
                Bot.Router.Add("modsonly", "Test", "", Roles.Mod, 0, 0, c => ran.Add("no"));
            }
        }
    }
}
