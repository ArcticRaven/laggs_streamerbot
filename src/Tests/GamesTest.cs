using LiteDB;
using Newtonsoft.Json.Linq;
using Xunit;

namespace CozyBot.Tests
{
    public class GamesTest
    {
        [Fact]
        public void A_game_adds_a_command_keeps_its_own_rows_and_is_listed()
        {
            Games games = null;
            using var test = new TestBot(b => new Dice(b), b => games = new Games(b));

            test.Say("Ana", "!roll");
            Assert.Equal(1, test.On(() => test.Bot.Store.Of<BsonDocument>("game_dice_rolls").Count()));

            JToken listed = Assert.Single(JArray.Parse(test.On(() => Json.Write(games.State()))));
            Assert.Equal("Dice", (string)listed["name"]);
            Assert.Equal("roll", (string)listed["commands"][0]);
        }

        sealed class Dice : GameModule
        {
            public Dice(Bot bot) : base(bot) { }
            public override string Name => "Dice";
            public override string Description => "Viewers roll a die.";
            protected override string Prefix => "dice";

            public override void Start() =>
                AddCommand("roll", "Rolls a die.", 0, 0, c => Rows<BsonDocument>("rolls").Insert(new BsonDocument { ["who"] = c.Message.Name }));
        }
    }
}
