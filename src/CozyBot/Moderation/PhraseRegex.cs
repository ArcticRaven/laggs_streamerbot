using System.Text;
using System.Text.RegularExpressions;

namespace CozyBot
{
    // Turns a typed word or phrase into a regex that also finds stretched, spaced out and number spellings.
    static class PhraseRegex
    {
        const string NotAfterLetter = @"(?<![^\W_])", NotBeforeLetter = @"(?![^\W_])", Gap = @"[\W_]*";

        // A star at the start or end lets the word go on there, as on Twitch.
        public static Term Make(string typed)
        {
            typed = typed.Trim();
            string text = TextForm.Fold(typed.Trim('*').Trim()).ToString();
            return new Term { Match = TermMatch.Pattern, Phrase = typed, Text = From(text, typed.StartsWith("*"), typed.EndsWith("*")) };
        }

        static string From(string text, bool openStart, bool openEnd)
        {
            if (!Regex.IsMatch(text, @"[^\W_]")) return Regex.Escape(text);
            bool hasLetters = Regex.IsMatch(text, @"\p{L}");
            var regex = new StringBuilder();
            if (!openStart && char.IsLetterOrDigit(text[0])) regex.Append(NotAfterLetter);
            for (int i = 0; i < text.Length;)
            {
                char c = text[i];
                int run = 1;
                while (i + run < text.Length && text[i + run] == c) run++;
                if (char.IsLetter(c)) regex.Append(c).Append(run > 1 ? "{2,}" : "+");
                else if (char.IsDigit(c)) for (int n = 0; n < run; n++) regex.Append(hasLetters ? OrLetter(c) : c.ToString());
                else
                {
                    while (i + run < text.Length && !char.IsLetterOrDigit(text[i + run])) run++;
                    if (i > 0 && i + run < text.Length) regex.Append(Gap);
                }
                i += run;
            }
            char last = text[text.Length - 1];
            if (openEnd || !char.IsLetterOrDigit(last)) return regex.ToString();
            if (char.IsLetter(last) && last != 's') regex.Append("(?:e?s+)?");
            return regex.Append(NotBeforeLetter).ToString();
        }

        static string OrLetter(char digit) => digit switch
        {
            '0' => "[0o]", '1' => "[1il]", '3' => "[3e]", '4' => "[4a]", '5' => "[5s]", '7' => "[7t]", _ => digit.ToString()
        };
    }
}
