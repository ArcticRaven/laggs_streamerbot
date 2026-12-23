namespace CozyBot
{
    // !psst and !sos
    public sealed class MessagesToHer : Module
    {
        const int MaxLength = 200;

        public MessagesToHer(Bot bot) : base(bot) { }

        public override void Start()
        {
            const Roles crew = Roles.Mod | Roles.Editor;
            Bot.Router.Add("psst", "Mods and Editors", "Shows a silent note on her screen.", crew, 0, 20, OnPsst);
            Bot.Router.Add("sos", "Mods and Editors", "Shows an urgent pop-up with a sound.", crew, 30, 30, OnSos);
        }

        void OnPsst(Call call)
        {
            string text = Text(call), user = call.Message.Name;
            if (text.Length == 0) { call.Reply("psstHelp"); return; }
            string card = Bot.Wording.Pick("psstCard", Platform.Twitch, "user", user, "text", text) ?? user + ": " + text;
            if (!Bot.Popups.Note(card)) call.Reply("psstFull", Words.About(Bot.Viewers.Find(call.Message.ViewerKey), "user", user));
        }

        // The card is shown even when its wording is switched off.
        void OnSos(Call call)
        {
            string text = Text(call), user = call.Message.Name;
            string card = text.Length == 0
                ? Bot.Wording.Pick("sosCardNoText", Platform.Twitch, "user", user)
                : Bot.Wording.Pick("sosCard", Platform.Twitch, "user", user, "text", text);
            bool shown = Bot.Popups.Sos(card ?? "SOS from " + user + ": " + text);
            call.Reply(shown ? "sosSent" : "sosFailed");
        }

        static string Text(Call call) => call.Input.Length > MaxLength ? call.Input.Substring(0, MaxLength) : call.Input;
    }
}
