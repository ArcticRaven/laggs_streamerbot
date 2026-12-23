using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using Streamer.bot.Common.Events;
using Xunit;

namespace CozyBot.Tests
{
    public class AlertsTest
    {
        [Fact]
        public void Alerts_queue_on_the_overlay_redeems_and_scenes_run_and_uploads_with_sound_are_refused()
        {
            using var test = new TestBot(s =>
            {
                s.Answers["ObsIsConnected"] = _ => true;
                s.Answers["ObsSendRaw"] = _ => "{\"scenes\":[{\"sceneIndex\":0,\"sceneName\":\"Break\"},{\"sceneIndex\":1,\"sceneName\":\"Desk\"}]}";
            }, b => new Alerts(b), b => new Redeems(b), b => new Scenes(b));
            string panel = Path.Combine(test.Root, "bot", "versions", "test", "panel");
            Directory.CreateDirectory(panel);
            File.WriteAllText(Path.Combine(panel, "dock.html"), "");
            string overlay = Path.Combine(test.Bot.VersionFolder, "overlay");
            Directory.CreateDirectory(overlay);
            File.WriteAllText(Path.Combine(overlay, "source.html"), "http://127.0.0.1:__PORT__/overlay/#__KEY__");
            test.Bot.Web.Start();
            try
            {
                test.Fire(EventType.TwitchFollow, "user", "Early", "userId", "1", "userName", "early");
                using WebResponse stream = Send(test, "GET", "overlay/events", null, File.ReadAllText(new Uri(test.Bot.Web.OverlayAddress).LocalPath));
                using var lines = new StreamReader(stream.GetResponseStream());
                Assert.Equal("{\"name\":\"hello\"}", lines.ReadLine());

                test.On(() => test.Bot.Settings.Set("alerts.bits.minimum", 50));
                Assert.Contains("\"Arial\"", Panel(test, "GET", "alerts/fonts"));
                test.On(() => test.Bot.Settings.Set("alerts.giftBomb.font", "Arial"));
                test.Fire(EventType.TwitchCheer, "user", "Ana", "userId", "2", "userName", "ana", "bits", 10);
                test.Fire(EventType.TwitchGiftSub, "user", "Ana", "userId", "2", "userName", "ana", "recipientUser", "Bo", "fromGiftBomb", true);
                test.Fire(EventType.TwitchGiftBomb, "user", "Ana", "userId", "2", "userName", "ana", "gifts", 14);
                for (int i = 1; i <= 14; i++) test.Bot.Handle(EventType.TwitchFollow, new() { ["user"] = "Viewer" + i, ["userId"] = "v" + i, ["userName"] = "viewer" + i });
                test.Settle();
                JToken first = Next(lines);
                Assert.Equal("giftBomb Arial", (string)first["kind"] + " " + (string)first["layers"][0]["font"]);
                Assert.Contains("14", (string)first["layers"][0]["text"]);
                var alerts = (Alerts)test.Bot.Modules[0];
                for (int i = 1; i <= 10; i++)
                {
                    test.On(alerts.ShowNext);
                    Assert.Contains("Viewer" + i, (string)Next(lines)["layers"][0]["text"]);
                }
                test.On(alerts.ShowNext);
                Assert.Equal("and 4 more", (string)Next(lines)["layers"][0]["text"]);
                test.On(alerts.ShowNext);

                test.On(() => { foreach (RedeemRule rule in test.Bot.Options.Redeems) rule.On = true; });
                test.Fire(EventType.TwitchRewardRedemption, "user", "Ana", "userName", "ana", "rewardName", "say hi");
                Assert.Equal(new[] { "Ana says hi to everyone!" }, test.Said);
                test.Fire(EventType.TwitchRewardRedemption, "user", "Ana", "userName", "ana", "rewardName", "Spotlight");
                Assert.Equal("Ana is in the spotlight", (string)Next(lines)["layers"][0]["text"]);

                Assert.Equal("[\"Desk\",\"Break\"]", Panel(test, "GET", "scenes"));
                test.On(() => test.Bot.Settings.Set("scenes", JArray.Parse("[{on:true,when:'focusBreak',scene:'Break'}]")));
                test.On(() => test.Bot.Hooks.Signal("focusBreak"));
                test.Settle();
                Assert.Equal("Break", test.Streamerbot.Calls.Single(c => c.Name == "ObsSetScene").Args[0]);

                Assert.Contains("sound track", Panel(test, "POST", "alerts/images?name=a.webm", Clip(1, 2)));
                Assert.Contains("PNG, GIF", Panel(test, "POST", "alerts/images?name=a.png", Encoding.ASCII.GetBytes("MZ not a picture")));
                Assert.Equal("my-cat.webm", (string)JObject.Parse(Panel(test, "POST", "alerts/images?name=..%2F..%2Fmy%20cat.png", Clip(1)))["name"]);
                Assert.True(File.Exists(Path.Combine(test.Root, "assets", "images", "my-cat.webm")));
                Assert.Equal("[]", Panel(test, "POST", "alerts/images/delete", Encoding.UTF8.GetBytes("{\"name\":\"my-cat.webm\"}")));
            }
            finally { test.Bot.Web.Stop(); }
        }

        static JToken Next(StreamReader lines)
        {
            string line;
            do line = lines.ReadLine(); while (line == "");
            return JObject.Parse(line)["data"];
        }

        static string Panel(TestBot test, string method, string path, byte[] body = null)
        {
            using WebResponse reply = Send(test, method, "api/" + path, body, test.Bot.Web.PanelAddress);
            using var reader = new StreamReader(reply.GetResponseStream());
            return reader.ReadToEnd();
        }

        static WebResponse Send(TestBot test, string method, string path, byte[] body, string addressWithKey)
        {
            var request = WebRequest.CreateHttp($"http://127.0.0.1:{test.Bot.Web.Port}/{path}");
            request.Method = method;
            request.Timeout = request.ReadWriteTimeout = 5000;
            request.Headers["Authorization"] = "Bearer " + addressWithKey.Split('#')[1];
            if (body != null) using (Stream stream = request.GetRequestStream()) stream.Write(body, 0, body.Length);
            try { return request.GetResponse(); }
            catch (WebException e) when (e.Response != null) { return e.Response; }
        }

        // The smallest file with the given track types: header, then a segment of unknown length holding the tracks.
        static byte[] Clip(params byte[] trackTypes)
        {
            byte[] tracks = trackTypes.SelectMany(t => new byte[] { 0xAE, 0x83, 0x83, 0x81, t }).ToArray();
            return new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x87, 0x42, 0x82, 0x84, (byte)'w', (byte)'e', (byte)'b', (byte)'m' }
                .Concat(new byte[] { 0x18, 0x53, 0x80, 0x67, 0xFF, 0x16, 0x54, 0xAE, 0x6B, (byte)(0x80 | tracks.Length) })
                .Concat(tracks).ToArray();
        }
    }
}
