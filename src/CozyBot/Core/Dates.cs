using System;
using System.Collections.Generic;
using System.Globalization;

namespace CozyBot
{
    // Dates in chat and in Stats, in the language she picked in Settings.
    public static class Dates
    {
        static readonly Dictionary<DateLanguage, (string Culture, string Day, string Year)> Forms = new()
        {
            [DateLanguage.English] = ("en-GB", "d MMMM", " yyyy"),
            [DateLanguage.AmericanEnglish] = ("en-US", "MMMM d", ", yyyy"),
            [DateLanguage.Dutch] = ("nl-NL", "d MMMM", " yyyy"),
            [DateLanguage.French] = ("fr-FR", "d MMMM", " yyyy"),
            [DateLanguage.German] = ("de-DE", "d. MMMM", " yyyy"),
            [DateLanguage.Italian] = ("it-IT", "d MMMM", " yyyy"),
            [DateLanguage.Portuguese] = ("pt-BR", "d 'de' MMMM", " 'de' yyyy"),
            [DateLanguage.Spanish] = ("es-ES", "d 'de' MMMM", " 'de' yyyy")
        };

        public static DateLanguage Language { get; set; }

        // "4 May 2025", "4 May" and "May".
        public static string Full(DateTime utc) => Show(utc, Forms[Language].Day + Forms[Language].Year);
        public static string Day(DateTime utc) => Show(utc, Forms[Language].Day);
        public static string ShortDay(DateTime utc) => Show(utc, Forms[Language].Day.Replace("MMMM", "MMM"));
        public static string Month(DateTime month) => month.ToString("MMMM", new CultureInfo(Forms[Language].Culture, false));

        static string Show(DateTime utc, string form) => utc.ToLocalTime().ToString(form, new CultureInfo(Forms[Language].Culture, false));
    }
}
