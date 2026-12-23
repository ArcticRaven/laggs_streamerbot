using System;
using System.Collections.Generic;
using System.Linq;

namespace CozyBot
{
    // !phrase ban "text" and !phrase allow "text", for mods.
    sealed class PhraseCommand
    {
        readonly Moderator moderator;

        public PhraseCommand(Moderator moderator) => this.moderator = moderator;

        WordLists Lists => moderator.Lists;

        // The replies never repeat the phrase.
        public void Run(Call call)
        {
            string[] parts = call.Input.Split(new[] { ' ' }, 2);
            string text = parts.Length < 2 ? "" : parts[1].Trim().Trim('"', '“', '”').Trim();
            switch (text.Length == 0 ? "" : parts[0].ToLowerInvariant())
            {
                case "ban": Ban(call, text); break;
                case "allow": Allow(call, text); break;
                default: call.Reply("phraseHelp"); break;
            }
        }

        void Ban(Call call, string text)
        {
            WordList list = Lists.All.First(l => l.BuiltIn == WordList.FromChat);
            Term term = PhraseRegex.Make(text);
            term.Note = "Added by " + call.Message.Name;
            AddResult result = Lists.Check(new[] { term }, list, false);
            if (result.Refused.Count > 0) { call.Reply("phraseInvalid"); return; }
            if (result.Broad.Count > 0) { call.Reply("phraseBroad"); return; }
            // Banning it takes back an earlier !phrase allow.
            List<Term> allowed = Lists.TermsOf(0).Where(t => IsSame(t.Text, text)).ToList();
            if (allowed.Count > 0) Lists.DeleteTerms(0, new HashSet<int>(allowed.Select(t => t.Id)));
            if (result.Added.Count > 0) Lists.Add(list.Id, result.Added, true);
            call.Reply(result.Added.Count > 0 || allowed.Count > 0 ? "phraseBanned" : "phraseAlready");
        }

        void Allow(Call call, string text)
        {
            if (moderator.IsHate(text)) { call.Reply("phraseRefused"); return; }
            WordList list = Lists.All.First(l => l.BuiltIn == WordList.FromChat);
            List<Term> banned = Lists.TermsOf(list.Id).Where(t => IsSame(t.Label, text)).ToList();
            if (banned.Count > 0) Lists.DeleteTerms(list.Id, new HashSet<int>(banned.Select(t => t.Id)));
            if (!moderator.IsOnAnyList(text)) { call.Reply(banned.Count > 0 ? "phraseAllowed" : "phraseAlready"); return; }
            AddResult result = Lists.Add(0, new[] { new Term { Text = text.Trim('*').Trim(), Allow = true } }, true);
            call.Reply(result.Refused.Count > 0 ? "phraseInvalid" : "phraseAllowed");
        }

        static bool IsSame(string a, string b) => TextForm.Fold(a).ToString() == TextForm.Fold(b).ToString();
    }
}
