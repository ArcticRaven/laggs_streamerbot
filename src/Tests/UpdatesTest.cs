using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using LiteDB;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface;
using Xunit;

namespace CozyBot.Tests
{
    public class UpdatesTest
    {
        [Fact]
        public void Updates_are_checked_installed_and_undone_and_a_purge_removes_what_the_preview_said()
        {
            using var releases = new Releases();
            Updater updater = null;
            Backups backups = null;
            Upkeep upkeep = null;
            using var test = new TestBot(
                b => updater = new Updater(b, releases.Source) { QuietTime = TimeSpan.Zero },
                b => backups = new Backups(b),
                b => upkeep = new Upkeep(b));
            string bot = Path.Combine(test.Root, "bot"), staged = Path.Combine(bot, "staged");
            Newtonsoft.Json.Linq.JObject State() => test.On(() => Newtonsoft.Json.Linq.JObject.Parse(Json.Write(updater.State())));
            void InstallAndWait()
            {
                test.On(updater.Install);
                Until(() => (string)State()["step"] is null or "switching" && !Directory.Exists(staged));
            }

            // Each damaged release is refused and leaves nothing behind.
            foreach ((string damage, string reason) in new[]
            {
                ("signature", "the signature"), ("zip", "the zip has the wrong"), ("path", "unexpected file"), ("file", "wrong fingerprint"), ("version", "the manifest is for")
            })
            {
                releases.Publish("1.1.0", damage);
                test.On(() => updater.Check(true));
                Until(() => (string)State().SelectToken("available.version") == "1.1.0" && !(bool)State()["checking"]);
                InstallAndWait();
                Assert.StartsWith("The download couldn’t be verified", (string)State()["problem"]);
                Assert.StartsWith(reason, (string)State().SelectToken("history[0].detail"));
                Assert.False(Directory.Exists(Path.Combine(bot, "versions", "1.1.0")));
                Assert.Null(test.Swapped);
            }

            // Data for the purge: an old stream with detail, and Ana, who was there.
            test.Say("Ana", "hello");
            test.On(() =>
            {
                Viewer ana = test.Bot.Viewers.See("tw:id-ana", "ana", "Ana");
                ana.Minutes = 500;
                ana.Streams = 9;
                DateTime old = DateTime.UtcNow.AddMonths(-14);
                var stream = new StreamRecord { StartUtc = old, EndUtc = old.AddHours(3), Totals = new StreamTotals { Known = 1 } };
                test.Bot.Store.Streams.Insert(stream);
                test.Bot.Store.Attendance.Insert(new Attendance { Id = "x", StreamId = stream.Id, Viewer = ana.Key });
                for (int i = 0; i < 180; i++) test.Bot.Store.Samples.Insert(new Sample { StreamId = stream.Id, Minute = i });
            });

            // A yes while live waits for the end of the stream.
            releases.Publish("1.1.0", null);
            test.GoLive();
            test.On(updater.Install);
            Assert.True((bool)State()["afterStream"]);
            Assert.Throws<InvalidValueException>(() => test.On(() => backups.Purge(new PurgeChoice(), "PURGE")));
            test.Fire(EventType.TwitchStreamOffline);
            Until(() => test.Swapped == "1.1.0");
            Assert.True(File.Exists(Path.Combine(bot, "versions", "1.1.0", "manifest.json")));
            Assert.False(Directory.Exists(staged));
            Assert.Contains(test.On(test.Bot.Store.Copies), c => c.Name.StartsWith("before-1.1.0-"));

            var choice = new PurgeChoice { What = PurgeKind.Detail, Months = 12 };
            (int people, int rows) = test.On(() => backups.Count(choice));
            Assert.Equal((1, 181), (people, rows));
            Assert.Throws<InvalidValueException>(() => test.On(() => backups.Purge(choice, "purge")));
            test.On(() => backups.Purge(choice, "PURGE"));
            Assert.Equal((0, 0), test.On(() => backups.Count(choice)));
            Assert.Equal(500, test.On(() => test.Bot.Viewers.Find("tw:id-ana").Minutes));
            Assert.Equal(1, test.On(() => test.Bot.Store.Streams.FindOne(s => s.Id > 0).Totals.Known));
            Assert.Empty(Directory.GetFiles(test.Bot.DataFolder, "*backup*"));
            Assert.True(test.On(() => test.Bot.Store.GetState<bool>("nothing", true)));

            test.On(() => test.Bot.Log.Info("Ana wrote to laggieo on twitch.tv/laggieo"));
            string report = test.On(upkeep.Report)();
            Assert.Contains("(name) wrote to (name) on twitch.tv/(name)", report);

            upkeep.StartupFolder = test.Root;
            test.On(() => upkeep.SetStartup(true));
            Assert.Single(Directory.GetFiles(test.Root, "*.lnk"));
            test.On(() => upkeep.SetStartup(false));
            Assert.Empty(Directory.GetFiles(test.Root, "*.lnk"));

            // The new version starts, and a breaking one after it is undone by the older version.
            test.Bot.Stop();
            string database = Path.Combine(test.Bot.DataFolder, "bot.db");
            Bot next = StartAgain(test, "1.1.0", b => updater = new Updater(b, releases.Source), b => backups = new Backups(b));
            try
            {
                string text = next.Loop.Ask(() => Json.Write(updater.State())).Result;
                Assert.Contains("Updated to 1.1.0", text);
                next.Loop.Ask(() =>
                {
                    next.Store.AddBreakingStep(2, next.Store.Backup("before-1.2.0"));
                    next.Store.SetState("written", "by 1.2.0");
                    return true;
                }).Wait();
            }
            finally { next.Stop(); }
            using (var newer = new LiteDatabase(database)) newer.UserVersion = 2;

            next = StartAgain(test, "1.1.0", b => backups = new Backups(b));
            try
            {
                Assert.Null(next.Loop.Ask(() => next.Store.GetState<string>("written")).Result);
                Assert.Equal(500, next.Loop.Ask(() => next.Viewers.Find("tw:id-ana").Minutes).Result);
                next.Loop.Ask(() =>
                {
                    backups.Create();
                    next.Store.SetState("written", "after the copy");
                    backups.Restore(next.Store.Copies().First(c => c.Name.StartsWith("manual-")).Name, "RESTORE");
                    return true;
                }).Wait();
            }
            finally { next.Stop(); }

            next = StartAgain(test, "1.1.0");
            try { Assert.Null(next.Loop.Ask(() => next.Store.GetState<string>("written")).Result); }
            finally { next.Stop(); }
        }

        static Bot StartAgain(TestBot test, string version, params Func<Bot, Module>[] modules)
        {
            string defaults = Path.Combine(test.Root, "bot", "versions", version, "defaults", "messages");
            Directory.CreateDirectory(defaults);
            foreach (string file in Directory.GetFiles(Path.Combine(test.Root, "bot", "versions", "test", "defaults", "messages")))
                File.Copy(file, Path.Combine(defaults, Path.GetFileName(file)), true);
            var bot = new Bot((IInlineInvokeProxy)test.Streamerbot.GetTransparentProxy(), test.Root, version, 1, v => { }) { ServePanel = false };
            bot.Start(b => modules.Select(m => m(b)));
            return bot;
        }

        static void Until(Func<bool> done)
        {
            for (int i = 0; i < 200; i++)
            {
                if (done()) return;
                Thread.Sleep(25);
            }
            Assert.Fail("Waited five seconds");
        }

        // A release page in memory, signed with a key made for this test.
        sealed class Releases : IDisposable
        {
            readonly RSA key = RSA.Create();
            readonly Dictionary<string, byte[]> files = new();

            public Releases() => Source = new UpdateSource
            {
                Repo = "someone/cozybot",
                Api = "https://git.test/api/v1",
                PublicKey = key.ToXmlString(false),
                Open = address => files.TryGetValue(address, out byte[] bytes) ? new MemoryStream(bytes) : null
            };

            public UpdateSource Source { get; }

            public void Publish(string version, string damage)
            {
                var contents = new Dictionary<string, string>
                {
                    ["CozyBot.dll"] = "bot", ["CozyBotHelper.exe"] = "helper", ["panel/js/app.js"] = "panel", ["panel/hand.ttf"] = "font"
                };
                if (damage == "path") contents["panel/../../../outside.js"] = "outside";
                byte[] zip = Zip(contents);
                Dictionary<string, string> hashes = contents.ToDictionary(c => c.Key, c => Hash(Encoding.UTF8.GetBytes(c.Value)));
                if (damage == "file") hashes["panel/js/app.js"] = hashes["CozyBot.dll"];
                byte[] manifest = Encoding.UTF8.GetBytes(Json.Write(new UpdateManifest
                {
                    Version = damage == "version" ? "1.0.0" : version, ZipSize = zip.Length, ZipSha256 = Hash(zip), Files = hashes
                }));
                byte[] signature = key.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                if (damage == "signature") manifest = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(manifest).Replace("\"minLoader\":0", "\"minLoader\":1"));
                if (damage == "zip") zip[zip.Length / 2] ^= 1;

                files["https://git.test/zip"] = zip;
                files["https://git.test/manifest"] = manifest;
                files["https://git.test/signature"] = signature;
                files["https://git.test/api/v1/repos/someone/cozybot/releases/latest"] = Encoding.UTF8.GetBytes(Json.Write(new Dictionary<string, object>
                {
                    ["tag_name"] = "v" + version,
                    ["body"] = "- Warmer welcomes",
                    ["assets"] = new[]
                    {
                        Asset(UpdateFiles.ZipName(version), "zip", zip), Asset("manifest.json", "manifest", manifest), Asset("manifest.sig", "signature", signature)
                    }
                }));
            }

            static object Asset(string name, string address, byte[] content) => new Dictionary<string, object>
            {
                ["name"] = name, ["size"] = content.Length, ["browser_download_url"] = "https://git.test/" + address
            };

            // The entry that climbs out of its folder can't exist on disk, so its name is changed inside the zip.
            static byte[] Zip(Dictionary<string, string> contents)
            {
                string folder = Path.Combine(Path.GetTempPath(), "cozybot-test-" + Guid.NewGuid().ToString("N")), zip = folder + ".zip";
                foreach (KeyValuePair<string, string> file in contents)
                {
                    string path = Path.Combine(folder, file.Key.Replace("..", "up"));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path, file.Value);
                }
                ZipFile.CreateFromDirectory(folder, zip);
                Encoding latin = Encoding.GetEncoding(28591);
                byte[] bytes = latin.GetBytes(latin.GetString(File.ReadAllBytes(zip)).Replace("/up/up/up/", "/../../../"));
                Directory.Delete(folder, true);
                File.Delete(zip);
                return bytes;
            }

            static string Hash(byte[] bytes)
            {
                using SHA256 sha = SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            }

            public void Dispose() => key.Dispose();
        }
    }
}
