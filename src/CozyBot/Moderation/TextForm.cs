using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CozyBot
{
    // One way of reading a message. Every character remembers where it came from in the text.
    public sealed class TextForm
    {
        // Cyrillic, Greek and small-capital letters, each followed by the Latin letter it looks like.
        const string LookAlikes =
            "аa вb еe кk мm нh оo пn рp сc тt уy хx іi ѕs јj ԁd ӏl ьb гr ԛq ԝw һh ћh αa βb γy εe ηn ιi κk νv οo " +
            "ρp ςs τt υu χx ωw μm ɡg ɑa ɩi ʀr ɴn ɪi ʙb ᴀa ᴄc ᴅd ᴇe ɢg ʜh ᴊj ᴋk ʟl ᴍm ᴏo ᴘp ᴛt ᴜu ᴠv ᴡw ʏy ᴢz ꜱs ꜰf";
        static readonly Dictionary<char, char> Twins = PairUp();

        readonly List<char> chars;
        readonly List<int> from;
        // In letters typed one at a time a word can start or end anywhere.
        readonly List<bool> loose;
        List<int> runs;

        TextForm(int size)
        {
            chars = new List<char>(size);
            from = new List<int>(size);
            loose = new List<bool>(size);
        }

        public int Length => chars.Count;
        public char this[int index] => chars[index];
        public int From(int index) => from[index];
        // How many times the letter was repeated before squeezing.
        public int Run(int index) => runs == null ? 1 : runs[index];
        public bool IsSqueezed => runs != null;
        public override string ToString() => new(chars.ToArray());

        static Dictionary<char, char> PairUp()
        {
            var twins = new Dictionary<char, char>();
            foreach (string pair in LookAlikes.Split(' ')) twins.Add(pair[0], pair[1]);
            return twins;
        }

        void Add(char c, int source, bool isLoose = false)
        {
            chars.Add(c);
            from.Add(source);
            loose.Add(isLoose);
        }

        static bool IsWord(char c) => char.IsLetterOrDigit(c);

        // True when a word can start or end just before this position.
        public bool IsEdge(int index) => index == 0 || index == Length || !IsWord(chars[index - 1]) || !IsWord(chars[index]);
        public bool IsLoose(int index) => index < Length && loose[index];

        // Lower case, without accents, styling or invisible characters.
        public static TextForm Fold(string text, bool lookAlikes = false)
        {
            var form = new TextForm(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c < 128) form.AddPlain(char.ToLowerInvariant(c), i);
                else if (char.IsSurrogatePair(text, i)) form.AddFolded(text, i++, 2, lookAlikes);
                else if (char.IsSurrogate(c)) form.AddPlain(' ', i);
                else form.AddFolded(text, i, 1, lookAlikes);
            }
            if (form.Length > 0 && form.chars[form.Length - 1] == ' ') form.RemoveLast();
            return form;
        }

        void RemoveLast()
        {
            chars.RemoveAt(Length - 1);
            from.RemoveAt(from.Count - 1);
            loose.RemoveAt(loose.Count - 1);
        }

        void AddFolded(string text, int index, int size, bool lookAlikes)
        {
            UnicodeCategory kind = CharUnicodeInfo.GetUnicodeCategory(text, index);
            if (IsInvisible(kind)) return;
            string plain = text.Substring(index, size);
            // Normalize throws on code points Unicode has not assigned.
            if (kind != UnicodeCategory.OtherNotAssigned) plain = plain.Normalize(NormalizationForm.FormKD).ToLowerInvariant();
            foreach (char c in plain)
            {
                if (IsInvisible(char.GetUnicodeCategory(c))) continue;
                char simple = Simplify(c);
                if (simple == '\0') continue;
                if (lookAlikes && Twins.TryGetValue(simple, out char twin)) simple = twin;
                AddPlain(simple, index);
            }
        }

        static bool IsInvisible(UnicodeCategory kind) =>
            kind is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format;

        static char Simplify(char c) => c switch
        {
            'ø' => 'o',
            'ł' => 'l',
            'đ' => 'd',
            'ı' => 'i',
            '‘' or '’' => '\'',
            '“' or '”' => '"',
            '‐' or '–' or '—' => '-',
            // Blank letters: the Hangul fillers and the empty braille cell.
            '\u115F' or '\u1160' or '\u2800' => '\0',
            _ => c
        };

        void AddPlain(char c, int source)
        {
            if (c <= ' ' || char.IsWhiteSpace(c))
            {
                if (Length == 0 || chars[Length - 1] == ' ') return;
                c = ' ';
            }
            Add(c, source);
        }

        // Digits and symbols read as letters. Null when there are none.
        public TextForm Leet()
        {
            var form = new TextForm(Length);
            bool changed = false;
            for (int i = 0; i < Length; i++)
            {
                char letter = LetterFor(chars[i], i + 1 < Length && IsWord(chars[i + 1]));
                changed |= letter != chars[i];
                form.Add(letter, from[i], loose[i]);
            }
            return changed ? form : null;
        }

        static char LetterFor(char c, bool wordGoesOn) => c switch
        {
            '0' => 'o',
            '1' => 'i',
            '!' when wordGoesOn => 'i',
            '3' => 'e',
            '4' or '@' => 'a',
            '5' or '$' => 's',
            '7' => 't',
            _ => c
        };

        // Letters typed one at a time, put back together. Null when there are none.
        public TextForm Join()
        {
            var form = new TextForm(Length);
            bool joined = false, afterSingle = false;
            int at = 0;
            while (at < Length)
            {
                int gap = at;
                while (at < Length && IsSeparator(chars[at])) at++;
                int start = at;
                while (at < Length && !IsSeparator(chars[at])) at++;
                bool single = IsSingle(start, at);
                bool close = single && afterSingle;
                for (int i = close ? start : gap; i < at; i++) form.Add(chars[i], from[i], close && i == start);
                joined |= close;
                afterSingle = single;
            }
            return joined ? form : null;
        }

        static bool IsSeparator(char c) => c is ' ' or '.' or '-' or '_';

        // One letter, perhaps repeated or with punctuation around it.
        bool IsSingle(int start, int end)
        {
            while (start < end && !IsWord(chars[start])) start++;
            while (end > start && !IsWord(chars[end - 1])) end--;
            if (start == end) return false;
            for (int i = start + 1; i < end; i++) if (chars[i] != chars[start]) return false;
            return true;
        }

        // Repeated letters become one, with the number of repeats kept in Run.
        public TextForm Squeeze()
        {
            var form = new TextForm(Length) { runs = new List<int>(Length) };
            for (int i = 0; i < Length; i++)
            {
                if (i > 0 && chars[i] == chars[i - 1] && char.IsLetter(chars[i])) { form.runs[form.runs.Count - 1]++; continue; }
                form.Add(chars[i], from[i], loose[i]);
                form.runs.Add(1);
            }
            return form;
        }
    }

    // The forms of one message, made when a list first needs them.
    public sealed class TextForms
    {
        readonly string text;
        readonly List<(string Name, TextForm Form)>[] made = new List<(string, TextForm)>[3];

        public TextForms(string text) => this.text = text;

        public string Text => text;

        readonly List<(string Text, TextForm Form)>[] readings = new List<(string, TextForm)>[3];

        // What the regexes read: the message as typed, then folded and decoded without squeezing. No form means as typed.
        public List<(string Text, TextForm Form)> ForPatterns(Strictness strictness)
        {
            if (readings[(int)strictness] is { } known) return known;
            var all = new List<(string Text, TextForm Form)> { (text, null) };
            TextForm folded = TextForm.Fold(text, strictness == Strictness.Strict);
            Add(folded);
            if (strictness != Strictness.Plain)
            {
                TextForm leet = folded.Leet();
                Add(leet);
                if (strictness == Strictness.Strict)
                {
                    Add(folded.Join());
                    Add(leet?.Join());
                }
            }
            return readings[(int)strictness] = all;

            void Add(TextForm form)
            {
                if (form?.ToString() is string read && !all.Exists(a => a.Text.Equals(read, StringComparison.OrdinalIgnoreCase))) all.Add((read, form));
            }
        }

        public List<(string Name, TextForm Form)> For(Strictness strictness) => made[(int)strictness] ??= Make(text, strictness);

        // The spellings a term is looked for in.
        public static List<TextForm> KeysFor(string term, Strictness strictness)
        {
            TextForm folded = TextForm.Fold(term, strictness == Strictness.Strict);
            if (strictness == Strictness.Plain) return new List<TextForm> { folded };
            var keys = new List<TextForm> { folded.Squeeze() };
            if (folded.Leet() is TextForm leet) keys.Add(leet.Squeeze());
            return keys;
        }

        static List<(string, TextForm)> Make(string text, Strictness strictness)
        {
            TextForm folded = TextForm.Fold(text, strictness == Strictness.Strict);
            var forms = new List<(string, TextForm)>();
            if (strictness == Strictness.Plain) { forms.Add(("Folded", folded)); return forms; }

            TextForm leet = folded.Leet();
            Add("Folded", folded);
            Add("Leet", leet);
            if (strictness == Strictness.Strict)
            {
                Add("Joined", folded.Join());
                Add("Joined leet", leet?.Join());
            }
            return forms;

            void Add(string name, TextForm form)
            {
                if (form != null) forms.Add((name, form.Squeeze()));
            }
        }
    }
}
