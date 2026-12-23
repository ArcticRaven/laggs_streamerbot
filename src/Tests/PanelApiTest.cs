using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using LiteDB;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CozyBot.Tests
{
    public class PanelApiTest
    {
        [Fact]
        public void The_panel_changes_options_and_wording_with_its_key_and_refuses_what_does_not_fit()
        {
            using var test = new TestBot(b => new PanelApi(b), b => new StreamInfo(b), b => new TwoCommands(b));
            string page = Path.Combine(test.Bot.VersionFolder, "panel", "dock.html");
            Directory.CreateDirectory(Path.GetDirectoryName(page));
            File.WriteAllText(page, "__PORT__ __KEY__");
            string overlay = Path.Combine(test.Bot.VersionFolder, "overlay", "source.html");
            Directory.CreateDirectory(Path.GetDirectoryName(overlay));
            File.WriteAllText(overlay, "");
            test.Bot.Web.Start();
            using var panel = new WebClient { BaseAddress = $"http://127.0.0.1:{test.Bot.Web.Port}/api/", Encoding = Encoding.UTF8 };
            (int Status, JToken Data) Call(string path, object body = null)
            {
                try { return (200, JToken.Parse(body == null ? panel.DownloadString(path) : panel.UploadString(path, Json.Write(body)))); }
                catch (WebException e) when (e.Response is HttpWebResponse refused) { return ((int)refused.StatusCode, null); }
            }

            Assert.Equal(401, Call("state").Status);
            panel.Headers.Add("Authorization", "Bearer " + File.ReadAllText(Path.Combine(test.Bot.DataFolder, "panel.key")));
            Assert.Equal("test", (string)Call("state").Data["version"]);

            Assert.True((bool)Call("settings/set", new { path = "focus.workMinutes", value = 50 }).Data["changed"]);
            Assert.Equal(400, Call("settings/set", new { path = "focus.workMinutes", value = 500 }).Status);
            Assert.Equal(400, Call("settings/set", new { path = "panel", value = new { passwordOn = true } }).Status);
            Assert.Equal(400, Call("settings/set", new { path = "panel.passwordOn", value = true }).Status);
            Assert.Equal(400, Call("settings/set", new { path = "scenes", value = new[] { new { when = "adStart", scene = "Ads", minutes = 9999 } } }).Status);

            Assert.Equal(400, Call("settings/set", new { path = "commands.tea.aliases", value = new[] { "java" } }).Status);
            Assert.Equal(400, Call("settings/set", new { path = "commands.tea.aliases", value = new[] { "coffee" } }).Status);
            test.On(() => test.Bot.Store.Of<BsonDocument>("commands_custom").Insert(new BsonDocument { ["_id"] = "biscuit", ["Aliases"] = new BsonArray { "cookie" } }));
            Assert.Equal(400, Call("settings/set", new { path = "commands.tea.aliases", value = new[] { "cookie" } }).Status);
            Assert.Equal("chai", (string)Call("settings/set", new { path = "commands.tea.aliases", value = new[] { " !Chai " } }).Data["value"].Single());
            Assert.Equal(new[] { "focus.workMinutes", "commands.tea.aliases" }.OrderBy(p => p),
                Call("settings").Data["changed"].Select(p => (string)p).OrderBy(p => p));

            Assert.Equal(400, Call("messages/set", new { key = "refused", on = true, variants = new[] { "/ban Ana" } }).Status);
            Call("messages/set", new { key = "refused", on = true, variants = new[] { "No luck, {user}." } });
            Assert.True((bool)Call("messages/test", new { key = "refused", text = "No luck, {user}." }).Data["sent"]);
            test.Settle();
            Assert.Equal("No luck, Juniper.", test.Said.Last());
            test.GoLive();
            Assert.False((bool)Call("messages/test", new { key = "refused", text = "Still no luck." }).Data["sent"]);

            Assert.Equal("message", (string)Call("undo", new { }).Data["undone"]);
            Assert.False(test.Bot.Wording.IsChanged("refused"));

            Assert.Equal(400, Call("stream-types/rename", new { from = "Craft", to = "games" }).Status);
            test.On(() => test.Bot.Store.Streams.Insert(new StreamRecord { Type = "Craft", EndUtc = DateTime.UtcNow, Segments = { new Segment { Type = "Craft", Category = "Art", CategoryId = "509660" } } }));
            Assert.Equal("Art", (string)Call("info").Data["lastStreamed"]["name"]);
            Call("settings/set", new { path = "setups", value = new[] { new { name = "day", type = "Craft" } } });
            Call("stream-types/rename", new { from = "Craft", to = "Making" });
            Assert.Equal(("Making", "Making"), (test.Bot.Options.General.StreamTypes[0], test.Bot.Options.Setups[0].Type));
            Assert.Equal("Making", test.On(() => test.Bot.Store.Streams.FindAll().Last().Segments[0].Type));
            Assert.Equal("stream type", (string)Call("undo", new { }).Data["undone"]);
            Assert.Equal("Craft", test.Bot.Options.Setups[0].Type);

            Assert.Equal(200, Call("password/set", new { password = "wool and tea" }).Status);
            Assert.Equal(423, Call("settings").Status);
            Assert.Equal(401, Call("unlock", new { password = "wool" }).Status);
            panel.Headers.Add("X-Session", (string)Call("unlock", new { password = "wool and tea" }).Data["session"]);
            JToken settings = Call("settings").Data;
            Assert.True((bool)settings["values"]["panel"]["passwordOn"]);
            Assert.DoesNotContain("passwordHash", settings.ToString());
            test.Bot.Web.Stop();
        }

        sealed class TwoCommands : Module
        {
            public TwoCommands(Bot bot) : base(bot) { }

            public override void Start()
            {
                Bot.Router.Add("tea", "Everyone", "", Roles.Everyone, 0, 0, c => { });
                Bot.Router.Add("coffee", "Everyone", "", Roles.Everyone, 0, 0, c => { }, "java");
            }
        }
    }
}
