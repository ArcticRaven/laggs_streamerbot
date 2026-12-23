using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Streamer.bot.Common.Events;
using Streamer.bot.Plugin.Interface.Model;
using Xunit;

namespace CozyBot.Tests
{
    public class ModerationTest
    {
        [Fact]
        public void Judges_messages_acts_and_keeps_a_record()
        {
            Moderator moderator = null;
            using var test = new TestBot(fake =>
            {
                fake.Answers["TwitchDeleteChatMessage"] = a => !(bool)a[1];
                fake.Answers["TwitchGetMods"] = _ => new List<TwitchUserInfo> { new() { UserId = "id-mo", UserLogin = "mo", UserName = "Mo" } };
                fake.Answers["SendWhisper"] = _ => true;
            }, b => moderator = new Moderator(b), b => new ModRecord(b), b => new Listener(b));
            WordLists lists = moderator.Lists;

            Assert.Equal(new[] { "hate", "harm", "sexual", "political", "spam", "chat" }, lists.All.Select(l => l.BuiltIn));
            int id = test.On(() => lists.Create("Mine", FilterState.Delete).Id);
            Edit("strictness", "strict");
            Add("plonk", "zzap*");
            Add("*grobb*");
            test.On(() => lists.Add(id, new[]
            {
                new Term { Text = "grobbly", Allow = true },
                new Term { Text = @"^v\d+$", Match = TermMatch.Pattern },
                new Term { Text = "*waves*", Match = TermMatch.Exact }
            }, false));

            // Spellings: plain, stretched, leet, look-alike letters, one letter at a time, styled, with invisible characters.
            string[] bad =
            {
                "what a plonk!", "PLOOONKK", "pl0nk", "рlоnk", "so p l o n k", "p.l.o.n.k", "p l o n k!", "p l o n k u",
                "ｐｌｏｎｋ", "pl\u200Bonk", "@plonk", "v12", "*waves*", "zzapper", "xgrobbx", "gr0bbbb"
            };
            foreach (string said in bad) Assert.True(Caught(said), said);
            foreach (string said in new[] { "plonker", "waves", "azzap", "grob", "grobbly wool", "wow!grobbly", "p.s. look at my yarn", "v12 yes", "hi @Mo" })
                Assert.False(Caught(said), said);
            Edit("strictness", "plain");
            Assert.False(Caught("pl0nk"));
            Assert.True(Caught("plonk"));

            // Every shipped pattern reads as words in the panel, and catches the words it shows.
            foreach (Term term in test.Bot.Store.Of<Term>("modterms").FindAll().Where(t => t.Words != null))
            {
                List<List<List<string>>> lines = PatternWords.Read(term.Text);
                Assert.True(lines != null, term.Label);
                foreach (List<List<string>> parts in lines)
                    for (int i = 0; i < parts.Max(p => p.Count); i++)
                    {
                        string said = string.Join(" ", parts.Select(p => p[i % p.Count])).Replace(PatternWords.Number, "5");
                        Assert.True(Regex.IsMatch(said, term.Text, RegexOptions.IgnoreCase), term.Label + ": " + said);
                    }
            }

            // The shipped filters, on messages that should go and messages that should stay.
            foreach (string said in new[] { "send nudes", "s3nd nud3s", "kys", "k y s", "go kill yourself", "who did you vote for?", "check my onlyfans", "take your top off" })
                Assert.True(Caught(said), said);
            foreach (string said in new[]
            {
                "smash that like button", "take it off the needles", "that trump card won it", "you look sexy in that hat", "a maine coon and a raccoon",
                "spic and span", "fire retardant yarn", "i hope you get more subs!", "the far right corner", "i have a graphics card", "nice view of the mountains", "sussex is lovely"
            }) Assert.False(Caught(said), said);

            // Mods ban and allow from chat. The bot never repeats the phrase, and a slur can't be allowed.
            test.Say("Mo", "!phrase ban \"grumble bees\"", 3);
            foreach (string said in new[] { "grumble bees", "GRUUMBLE   beees", "grumble-b33s", "the grumblebees!" }) Assert.True(Caught(said), said);
            Assert.False(Caught("grumble at bees"));
            test.Say("Mo", "!phrase allow grumble bees", 3);
            Assert.False(Caught("grumble bees"));
            test.Say("Mo", "!phrase ban the", 3);
            Assert.False(Caught("the"));
            test.Say("Mo", "!phrase allow \"send nudes\"", 3);
            Assert.False(Caught("send nudes"));
            test.Say("Mo", "!phrase ban \"send nudes\"", 3);
            Assert.True(Caught("send nudes"));
            Assert.DoesNotContain(test.Said, t => t.Contains("grumble") || t.Contains("nudes"));

            // Her own account deletes when the bot's is refused. A removed message goes no further.
            test.Say("Ana", "plonk");
            test.Say("Mo", "plonk", 3);
            Assert.Equal("Mo: plonk", Listener.Heard.Last());
            Assert.DoesNotContain("Ana: plonk", Listener.Heard);
            Assert.Equal(new[] { true, false }, test.Streamerbot.Calls.Where(c => c.Name == "TwitchDeleteChatMessage").Select(c => (bool)c.Args[1]));
            Assert.Equal("deleted", test.Bot.Store.ModLog.FindOne(m => m.Viewer == "tw:id-ana").Action);
            Assert.Equal(1, test.Bot.Viewers.Find("tw:id-ana").Removed);

            test.Say("Bea", "look at https://twitch.tv@evil.example/x");
            Assert.Single(test.Said, t => t.Contains("links"));
            test.Say("Bea", "https://clips.twitch.tv/abc is fine");
            test.Say("Mo", "!permit @Bea", 3);
            test.Say("Bea", "see my shop etsy.com");
            test.Say("Bea", "and again etsy.com");
            Assert.Equal(2, Listener.Heard.Count(h => h.StartsWith("Bea")));

            Edit("state", "watch");
            test.Say("Ana", "plonk again");
            Assert.Equal("Ana: plonk again", Listener.Heard.Last());
            // A watched list doesn't shield a message from the filters that delete.
            test.Say("Ana", "plonk at etsy.com");
            Assert.Equal("Ana: plonk again", Listener.Heard.Last());

            // Notes are whispered. The same command in chat saves nothing.
            test.Say("Mo", "!note @Ana in chat", 3);
            test.Fire(EventType.TwitchBotWhisper, "userId", "id-ana", "userName", "ana", "user", "Ana", "message", "!note @Mo not a mod");
            test.Fire(EventType.TwitchBotWhisper, "userId", "id-mo", "userName", "mo", "user", "Mo", "message", "!note @Ana was rude twice");
            test.Fire(EventType.TwitchUserTimedOut, "userId", "id-ana", "userName", "ana", "duration", 60, "reason", "rude", "createdByDisplayName", "Mo");
            test.Fire(EventType.TwitchBotWhisper, "userId", "id-mo", "userName", "mo", "user", "Mo", "message", "!notes @Ana");
            Assert.Equal(new[] { "was rude twice", "rude" }, test.Bot.Store.ModNotes.FindAll().Select(n => n.Text));
            string whisper = (string)test.Streamerbot.Calls.Last(c => c.Name == "SendWhisper").Args[1];
            Assert.Contains("removed messages 2, timeouts 1", whisper);
            Assert.Contains("was rude twice", whisper);

            // An undone change is back in force and in the database.
            int before = lists.TermsOf(id).Count;
            test.On(() => lists.DeleteTerms(id, new HashSet<int>(lists.TermsOf(id).Select(t => t.Id))));
            Assert.False(Caught("plonk"));
            test.On(() => test.Bot.Undo.Step());
            Assert.True(Caught("plonk"));
            Assert.Equal(before, test.Bot.Store.Of<Term>("modterms").Count(t => t.ListId == id));

            int sent = test.On(() => lists.Create("Sent", FilterState.Delete).Id);
            test.On(() => test.Bot.Store.Of<SentTerm>("modsent").Insert(new SentTerm { ListId = sent, Text = "plonk" }));
            Assert.Throws<InvalidValueException>(() => test.On(() => test.Bot.Undo.Step()));
            test.On(() => test.Bot.Store.Of<SentTerm>("modsent").DeleteAll());
            test.On(() => test.Bot.Undo.Step());
            Assert.DoesNotContain(lists.All, l => l.Id == sent);

            IEnumerable<Term> typed = new[] { "plonk", "x", "a*b*", "*yarn*", "cat" }.Select(t => WordLists.Parse(t, TermMatch.Word));
            AddResult check = test.On(() => lists.Check(typed, lists.Get(id), false));
            Assert.Equal((1, 2, 2, 0), (check.Duplicates.Count, check.Refused.Count, check.Broad.Count, check.Added.Count));

            bool Caught(string said)
            {
                var message = new ChatMessage { UserId = "x", Login = "x", Name = "x", Text = said, Roles = Roles.Everyone };
                return test.On(() => moderator.Check(moderator.ReadTest(message, true, false)) != null);
            }

            void Add(params string[] terms) => test.On(() => lists.Add(id, terms.Select(t => WordLists.Parse(t, TermMatch.Word)), false));
            void Edit(string name, string value) => test.On(() => lists.Edit(id, new JObject { [name] = value }));
        }

        sealed class Listener : Module
        {
            public static readonly List<string> Heard = new();
            public Listener(Bot bot) : base(bot) => Heard.Clear();
            public override void Start() => Bot.Heard += m => Heard.Add(m.Name + ": " + m.Text);
        }
    }
}
