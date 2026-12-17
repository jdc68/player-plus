namespace PlayerPlus.Core.Playback;

public enum TrackKind
{
    Video,
    Audio,
    Subtitle,
}

public sealed record MediaTrack(long Id, TrackKind Kind, string? Language, string? Title, bool External, bool Selected)
{
    // "English · SDH", "Russian", "Commentary", or "Track 3" when the file says nothing
    public string Label
    {
        get
        {
            var language = Tracks.LanguageName(Language);
            var title = string.IsNullOrWhiteSpace(Title) ? null : Title.Trim();
            var text = (language, title) switch
            {
                (null, null) => $"Track {Id}",
                (null, _) => title,
                (_, null) => language,
                _ when string.Equals(language, title, StringComparison.OrdinalIgnoreCase) => language,
                _ => $"{language} · {title}",
            };
            return External ? $"{text} (file)" : text;
        }
    }
}

public static class Tracks
{
    private static readonly Dictionary<string, string> Names = BuildNames();

    // mpv gives ISO 639 codes: "eng", "rus", "en", "pt-BR"; the app runs without culture data, so the names live here
    public static string? LanguageName(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var key = code.Trim();
        if (Names.TryGetValue(key, out var name)) return name;
        var dash = key.IndexOfAny(['-', '_']);
        if (dash > 0 && Names.TryGetValue(key[..dash], out name)) return name;
        return key;
    }

    // the language picked last time first, then what the file marks, then the first one
    public static MediaTrack? Pick(IEnumerable<MediaTrack> tracks, TrackKind kind, string? language)
    {
        var list = tracks.Where(t => t.Kind == kind).ToList();
        if (list.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(language))
        {
            var same = list.FirstOrDefault(t => SameLanguage(t.Language, language));
            if (same != null) return same;
        }
        return list[0];
    }

    public static bool SameLanguage(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        return string.Equals(LanguageName(a), LanguageName(b), StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, string> BuildNames()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, codes) in new[]
        {
            ("English", "en eng"),
            ("Russian", "ru rus"),
            ("Ukrainian", "uk ukr"),
            ("Belarusian", "be bel"),
            ("German", "de deu ger"),
            ("French", "fr fra fre"),
            ("Spanish", "es spa"),
            ("Portuguese", "pt por"),
            ("Italian", "it ita"),
            ("Dutch", "nl nld dut"),
            ("Polish", "pl pol"),
            ("Czech", "cs ces cze"),
            ("Slovak", "sk slk slo"),
            ("Hungarian", "hu hun"),
            ("Romanian", "ro ron rum"),
            ("Moldovan", "mo mol"),
            ("Bulgarian", "bg bul"),
            ("Serbian", "sr srp"),
            ("Croatian", "hr hrv"),
            ("Slovenian", "sl slv"),
            ("Greek", "el ell gre"),
            ("Turkish", "tr tur"),
            ("Swedish", "sv swe"),
            ("Norwegian", "no nor nb nob nn nno"),
            ("Danish", "da dan"),
            ("Finnish", "fi fin"),
            ("Estonian", "et est"),
            ("Latvian", "lv lav"),
            ("Lithuanian", "lt lit"),
            ("Icelandic", "is isl ice"),
            ("Irish", "ga gle"),
            ("Welsh", "cy cym wel"),
            ("Catalan", "ca cat"),
            ("Basque", "eu eus baq"),
            ("Galician", "gl glg"),
            ("Albanian", "sq sqi alb"),
            ("Macedonian", "mk mkd mac"),
            ("Georgian", "ka kat geo"),
            ("Armenian", "hy hye arm"),
            ("Azerbaijani", "az aze"),
            ("Kazakh", "kk kaz"),
            ("Uzbek", "uz uzb"),
            ("Hebrew", "he heb iw"),
            ("Arabic", "ar ara"),
            ("Persian", "fa fas per"),
            ("Hindi", "hi hin"),
            ("Bengali", "bn ben"),
            ("Urdu", "ur urd"),
            ("Tamil", "ta tam"),
            ("Telugu", "te tel"),
            ("Thai", "th tha"),
            ("Vietnamese", "vi vie"),
            ("Indonesian", "id ind"),
            ("Malay", "ms msa may"),
            ("Filipino", "fil tl tgl"),
            ("Chinese", "zh zho chi"),
            ("Japanese", "ja jpn"),
            ("Korean", "ko kor"),
            ("Mongolian", "mn mon"),
            ("Latin", "la lat"),
            ("Esperanto", "eo epo"),
            ("Swahili", "sw swa"),
            ("Afrikaans", "af afr"),
        })
        {
            foreach (var code in codes.Split(' ')) names[code] = name;
        }
        return names;
    }
}
