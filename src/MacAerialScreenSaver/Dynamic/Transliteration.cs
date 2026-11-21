using System.Text;
using System.Text.RegularExpressions;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>How the lyrics are shown: as found, in Urdu script, or in Roman (Latin) letters.</summary>
internal enum LyricsScript { Original, Urdu, Roman }

/// <summary>What script (and, for Latin text, what kind of text) the lyrics are written in.</summary>
internal enum TextScript { Unknown, Latin, RomanHindi, Devanagari, Gurmukhi, Arabic }

/// <summary>
/// Works out what the lyrics are written in. Devanagari (Hindi), Gurmukhi (Punjabi) and Arabic script (Urdu) are recognised by their letters.
/// Latin text is "Roman Hindi/Urdu" only when it contains several words that are strongly Hindi/Urdu and rare in English; otherwise it is left alone,
/// because converting English lyrics would damage them.
/// </summary>
internal static class ScriptDetector
{
    private static readonly HashSet<string> RomanHindiWords = new(StringComparer.Ordinal)
    {
        "hai", "hain", "hoon", "hun", "nahi", "nahin", "mera", "meri", "mere", "tera", "teri", "tere", "tum", "tumhe", "tumhein", "tumko", "hum", "humein",
        "dil", "pyar", "pyaar", "ishq", "ishk", "mohabbat", "muhabbat", "kya", "kyun", "kyu", "aur", "bhi", "woh", "wo", "yeh", "ye", "kuch", "koi",
        "zindagi", "jaan", "jaana", "jaane", "raha", "rahi", "rahe", "gaya", "gayi", "gaye", "sanam", "sajna", "sajan", "yaar", "yaara", "saath", "sath",
        "khuda", "duniya", "raat", "aankhon", "aankhein", "nazar", "khwab", "sapna", "sapne", "tujhe", "tujhko", "mujhe", "mujhko", "mein", "kabhi",
        "abhi", "phir", "jab", "jahan", "wahan", "yahan", "kahan", "kaise", "kaisa", "aise", "waise", "lekin", "magar", "yaad", "intezaar", "intezar",
        "chahta", "chahti", "chaand", "baarish", "dard", "bewafa", "wafa", "dua", "rab", "meherbaan", "tumse", "tujhse", "humse", "usse", "isse", "kisi", "sabse",
    };

    private static readonly Regex WordRx = new(@"[A-Za-z']+", RegexOptions.Compiled);

    /// <summary>Letters that exist in Urdu but not in Arabic or Persian.</summary>
    private static readonly HashSet<char> UrduOnly = new() { 'ٹ', 'ڈ', 'ڑ', 'ں', 'ے', 'ھ', 'ۓ', 'ہ' };

    public static TextScript Detect(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return TextScript.Unknown;
        int dev = 0, gur = 0, ara = 0, lat = 0;
        bool urduLetter = false;
        foreach (char c in text)
        {
            if (c >= 'ऀ' && c <= 'ॿ') dev++;
            else if (c >= '਀' && c <= '੿') gur++;
            else if ((c >= '؀' && c <= 'ۿ') || (c >= 'ݐ' && c <= 'ݿ') || (c >= 'ﭐ' && c <= '﷿') || (c >= 'ﹰ' && c <= '﻿'))
            {
                ara++;
                if (UrduOnly.Contains(c)) urduLetter = true;
            }
            else if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')) lat++;
        }

        int total = dev + gur + ara + lat;
        if (total == 0) return TextScript.Unknown;
        if (dev * 2 >= total) return TextScript.Devanagari;
        if (gur * 2 >= total) return TextScript.Gurmukhi;
        if (ara * 2 >= total) return urduLetter ? TextScript.Arabic : TextScript.Unknown; // Arabic or Persian lyrics are not Urdu: no conversion
        return LooksLikeRomanHindi(text) ? TextScript.RomanHindi : TextScript.Latin;
    }

    public static bool LooksLikeRomanHindi(string text)
    {
        int words = 0, hits = 0;
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in WordRx.Matches(text))
        {
            words++;
            string w = m.Value.ToLowerInvariant();
            if (RomanHindiWords.Contains(w))
            {
                hits++;
                distinct.Add(w);
            }
        }

        if (words == 0) return false;
        return distinct.Count >= 3 || (distinct.Count >= 2 && hits * 5 >= words);
    }
}

/// <summary>Which conversions exist for lyrics written in a given script, and how reliable they are.</summary>
internal static class Transliterator
{
    public static bool CanConvert(TextScript from, LyricsScript to) => from switch
    {
        TextScript.Devanagari or TextScript.Gurmukhi => true,
        TextScript.Arabic => true,
        TextScript.RomanHindi => true,
        _ => to == LyricsScript.Original,
    };

    /// <summary>True when the result is a best-effort reading rather than a rule-exact one (Urdu has no short vowels; Roman spelling is not standardised).</summary>
    public static bool IsApproximate(TextScript from, LyricsScript to) => to != LyricsScript.Original
        && ((from == TextScript.Arabic && to == LyricsScript.Roman) || (from == TextScript.RomanHindi && to == LyricsScript.Urdu));

    /// <summary>Converts text line by line (line breaks are kept exactly).</summary>
    public static string Convert(string? text, TextScript from, LyricsScript to)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        if (to == LyricsScript.Original || !CanConvert(from, to)) return text;
        string[] lines = text.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++) lines[i] = ConvertLine(lines[i], from, to);
        return string.Join("\n", lines);
    }

    public static string ConvertLine(string line, TextScript from, LyricsScript to)
    {
        if (line.Length == 0 || to == LyricsScript.Original) return line;
        switch (from)
        {
            case TextScript.Devanagari:
                return to == LyricsScript.Urdu ? IndicEngine.ToUrdu(line) : IndicEngine.ToRoman(line);
            case TextScript.Gurmukhi:
            {
                string dev = GurmukhiBridge.ToDevanagari(line);
                return to == LyricsScript.Urdu ? IndicEngine.ToUrdu(dev) : IndicEngine.ToRoman(dev);
            }

            case TextScript.Arabic:
                return to == LyricsScript.Roman ? UrduRoman.ToRoman(line) : line;
            case TextScript.RomanHindi:
                return to == LyricsScript.Urdu ? UrduRoman.ToUrdu(line) : line;
            default:
                return line;
        }
    }

    /// <summary>The same lyric in Roman letters, for comparing a title or artist written in another script with one written in Latin letters.</summary>
    public static string ToRomanForMatching(string text)
    {
        TextScript script = ScriptDetector.Detect(text);
        return script is TextScript.Devanagari or TextScript.Gurmukhi or TextScript.Arabic ? Convert(text, script, LyricsScript.Roman) : text;
    }

    public static bool IsRightToLeft(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        int rtl = 0, other = 0;
        foreach (char c in text)
        {
            if (!char.IsLetter(c)) continue;
            if ((c >= '؀' && c <= 'ۿ') || (c >= 'ݐ' && c <= 'ݿ') || (c >= 'ﭐ' && c <= '﷿') || (c >= 'ﹰ' && c <= '﻿')) rtl++;
            else other++;
        }

        return rtl > 0 && rtl >= other;
    }
}

/// <summary>
/// Gurmukhi (Punjabi) has the same sound structure as Devanagari, so it is first mapped letter by letter onto Devanagari and then goes through the same
/// engine. The Gurmukhi gemination mark (addak) doubles the following consonant; the three vowel carriers combine with their signs into whole vowels.
/// </summary>
internal static class GurmukhiBridge
{
    private static readonly Dictionary<char, char> Map = new()
    {
        ['ਆ'] = 'आ', ['ਇ'] = 'इ', ['ਈ'] = 'ई', ['ਉ'] = 'उ', ['ਊ'] = 'ऊ', ['ਏ'] = 'ए', ['ਐ'] = 'ऐ', ['ਓ'] = 'ओ', ['ਔ'] = 'औ', // independent vowel letters
        ['ਁ'] = 'ँ', ['ਂ'] = 'ं', ['ੰ'] = 'ं', ['ਃ'] = 'ः',
        ['ਸ'] = 'स', ['ਹ'] = 'ह', ['ਕ'] = 'क', ['ਖ'] = 'ख', ['ਗ'] = 'ग', ['ਘ'] = 'घ', ['ਙ'] = 'ङ',
        ['ਚ'] = 'च', ['ਛ'] = 'छ', ['ਜ'] = 'ज', ['ਝ'] = 'झ', ['ਞ'] = 'ञ',
        ['ਟ'] = 'ट', ['ਠ'] = 'ठ', ['ਡ'] = 'ड', ['ਢ'] = 'ढ', ['ਣ'] = 'ण',
        ['ਤ'] = 'त', ['ਥ'] = 'थ', ['ਦ'] = 'द', ['ਧ'] = 'ध', ['ਨ'] = 'न',
        ['ਪ'] = 'प', ['ਫ'] = 'फ', ['ਬ'] = 'ब', ['ਭ'] = 'भ', ['ਮ'] = 'म',
        ['ਯ'] = 'य', ['ਰ'] = 'र', ['ਲ'] = 'ल', ['ਵ'] = 'व', ['ੜ'] = 'ड',
        ['਼'] = '़', ['ਾ'] = 'ा', ['ਿ'] = 'ि', ['ੀ'] = 'ी', ['ੁ'] = 'ु', ['ੂ'] = 'ू', ['ੇ'] = 'े', ['ੈ'] = 'ै', ['ੋ'] = 'ो', ['ੌ'] = 'ौ', ['੍'] = '्',
        ['੦'] = '०', ['੧'] = '१', ['੨'] = '२', ['੩'] = '३', ['੪'] = '४', ['੫'] = '५', ['੬'] = '६', ['੭'] = '७', ['੮'] = '८', ['੯'] = '९',
    };

    private static readonly Dictionary<string, string> Words = new(StringComparer.Ordinal)
    {
        ["ਇਹ"] = "यह", ["ਇਹੋ"] = "यही", ["ਇਹਨਾਂ"] = "इन", ["ਉਹ"] = "वह", ["ਉਹਨਾਂ"] = "उन", ["ਕਿਹਾ"] = "कहा", ["ਕਿਹੜਾ"] = "कौन", ["ਜਿਹਾ"] = "जैसा",
    };

    private static bool IsConsonantSource(char c) => c >= 'ਕ' && c <= 'ਹ' || c == 'ੜ' || c == 'ਸ' || c == 'ਹ';

    public static string ToDevanagari(string text)
    {
        string s = text.Normalize(NormalizationForm.FormC); // splits the pre-combined nukta letters into letter + nukta
        // Words whose spelling does not follow letter-for-letter (the final ਹ of ਇਹ / ਉਹ is a vowel length, not an "h"): replaced as whole words first.
        s = System.Text.RegularExpressions.Regex.Replace(s, "[\\u0A01-\\u0A76]+", m => Words.TryGetValue(m.Value, out string? w) ? w : m.Value);
        var sb = new StringBuilder(s.Length + 8);
        bool geminate = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            char next = i + 1 < s.Length ? s[i + 1] : '\0';
            if (c == 'ਅ' || c == 'ੳ' || c == 'ੲ')
            {
                string? whole = (c, next) switch
                {
                    ('ਅ', 'ਾ') => "आ",
                    ('ਅ', 'ੈ') => "ऐ",
                    ('ਅ', 'ੌ') => "औ",
                    ('ੳ', 'ੁ') => "उ",
                    ('ੳ', 'ੂ') => "ऊ",
                    ('ੳ', 'ੋ') => "ओ",
                    ('ੲ', 'ਿ') => "इ",
                    ('ੲ', 'ੀ') => "ई",
                    ('ੲ', 'ੇ') => "ए",
                    _ => null,
                };
                if (whole is not null)
                {
                    sb.Append(whole);
                    i++;
                }
                else
                {
                    sb.Append(c == 'ਅ' ? 'अ' : c == 'ੳ' ? 'उ' : 'इ');
                }

                continue;
            }

            if ((c == 'ਸ' || c == 'ਲ') && next == '਼')
            {
                sb.Append(c == 'ਸ' ? 'श' : 'ळ'); // sh and the retroflex l have their own letters in Devanagari
                i++;
                continue;
            }

            if (c == 'ੰ' && next == 'ਮ')
            {
                continue; // a nasal before ਮ is that ਮ itself (ਲੰਮੀ = لمی): writing an extra nasal would give "لنمی"
            }

            if (c == 'ੱ')
            {
                geminate = true; // doubles the next consonant
                continue;
            }

            if (Map.TryGetValue(c, out char d))
            {
                if (geminate && IsConsonantSource(c))
                {
                    sb.Append(d).Append('्');
                    geminate = false;
                }

                sb.Append(d);
                if (c == 'ੜ') sb.Append('़'); // ੜ is the flapped r: ड़
                continue;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }
}

/// <summary>
/// Devanagari to Urdu script and to Roman letters, by the sound rules of Hindi/Urdu rather than letter swapping:
/// the inherent "a" is not written in Urdu, long vowels become alif / vav / ye, a nasal before a consonant becomes noon and at the end noon-ghunna,
/// aspirated and retroflex consonants use the Urdu digraphs (bh = بھ, ṭ = ٹ), doubled consonants take a shadda, and a table of very common words
/// (the grammar words and Arabic/Persian-origin words whose Urdu spelling is not what the sounds alone would give) is applied first.
/// Roman output drops the inherent "a" where Hindi does (word end, and inside longer words).
/// </summary>
internal static class IndicEngine
{
    private const char Halant = '्', Nukta = '़', Anusvara = 'ं', Chandrabindu = 'ँ', Visarga = 'ः', Shadda = 'ّ';

    private static readonly Dictionary<char, string> UrduCons = new()
    {
        ['क'] = "ک", ['ख'] = "کھ", ['ग'] = "گ", ['घ'] = "گھ", ['ङ'] = "ن",
        ['च'] = "چ", ['छ'] = "چھ", ['ज'] = "ج", ['झ'] = "جھ", ['ञ'] = "ن",
        ['ट'] = "ٹ", ['ठ'] = "ٹھ", ['ड'] = "ڈ", ['ढ'] = "ڈھ", ['ण'] = "ن",
        ['त'] = "ت", ['थ'] = "تھ", ['द'] = "د", ['ध'] = "دھ", ['न'] = "ن",
        ['प'] = "پ", ['फ'] = "پھ", ['ब'] = "ب", ['भ'] = "بھ", ['म'] = "م",
        ['य'] = "ی", ['र'] = "ر", ['ल'] = "ل", ['व'] = "و", ['श'] = "ش", ['ष'] = "ش", ['स'] = "س", ['ह'] = "ہ", ['ळ'] = "ل",
    };

    private static readonly Dictionary<char, string> UrduNukta = new()
    {
        ['क'] = "ق", ['ख'] = "خ", ['ग'] = "غ", ['ज'] = "ز", ['ड'] = "ڑ", ['ढ'] = "ڑھ", ['फ'] = "ف",
    };

    private static readonly Dictionary<char, string> RomanCons = new()
    {
        ['क'] = "k", ['ख'] = "kh", ['ग'] = "g", ['घ'] = "gh", ['ङ'] = "n",
        ['च'] = "ch", ['छ'] = "chh", ['ज'] = "j", ['झ'] = "jh", ['ञ'] = "n",
        ['ट'] = "t", ['ठ'] = "th", ['ड'] = "d", ['ढ'] = "dh", ['ण'] = "n",
        ['त'] = "t", ['थ'] = "th", ['द'] = "d", ['ध'] = "dh", ['न'] = "n",
        ['प'] = "p", ['फ'] = "ph", ['ब'] = "b", ['भ'] = "bh", ['म'] = "m",
        ['य'] = "y", ['र'] = "r", ['ल'] = "l", ['व'] = "v", ['श'] = "sh", ['ष'] = "sh", ['स'] = "s", ['ह'] = "h", ['ळ'] = "l",
    };

    private static readonly Dictionary<char, string> RomanNukta = new()
    {
        ['क'] = "q", ['ख'] = "kh", ['ग'] = "gh", ['ज'] = "z", ['ड'] = "r", ['ढ'] = "rh", ['फ'] = "f",
    };

    // Whole words whose Urdu spelling is not what the sounds alone give. Keys are written without the nukta dot as well (see Normalised).
    private static readonly Dictionary<string, string> UrduWords = Normalised(new Dictionary<string, string>
    {
        ["यह"] = "یہ", ["ये"] = "یہ", ["वो"] = "وہ", ["वह"] = "وہ", ["कि"] = "کہ", ["और"] = "اور", ["औ"] = "او",
        ["इश्क़"] = "عشق", ["इश्क"] = "عشق", ["मोहब्बत"] = "محبت", ["मुहब्बत"] = "محبت", ["दुआ"] = "دعا", ["दुआएं"] = "دعائیں",
        ["ज़िन्दगी"] = "زندگی", ["ज़िंदगी"] = "زندگی", ["ज़िंदगी"] = "زندگی", ["नज़र"] = "نظر", ["नज़रें"] = "نظریں", ["अल्लाह"] = "اللہ", ["ख़ुदा"] = "خدا",
        ["इंतज़ार"] = "انتظار", ["इंतेज़ार"] = "انتظار", ["ख़्वाब"] = "خواب", ["वक़्त"] = "وقت", ["ग़म"] = "غم", ["आँखें"] = "آنکھیں", ["आंखें"] = "آنکھیں",
        ["इबादत"] = "عبادت", ["इनायत"] = "عنایت", ["आशिक़"] = "عاشق", ["आशिक़ी"] = "عاشقی", ["अश्क"] = "اشک", ["इजाज़त"] = "اجازت",
        ["मैं"] = "میں", ["में"] = "میں", ["हूँ"] = "ہوں", ["हूं"] = "ہوں", ["है"] = "ہے", ["हैं"] = "ہیں", ["हो"] = "ہو", ["नहीं"] = "نہیں", ["नही"] = "نہیں",
        ["तू"] = "تو", ["तो"] = "تو", ["मेरा"] = "میرا", ["मेरी"] = "میری", ["मेरे"] = "میرے", ["तेरा"] = "تیرا", ["तेरी"] = "تیری", ["तेरे"] = "تیرے",
        ["क्या"] = "کیا", ["क्यों"] = "کیوں", ["क्यूँ"] = "کیوں", ["कौन"] = "کون", ["कोई"] = "کوئی", ["कुछ"] = "کچھ", ["वहाँ"] = "وہاں", ["यहाँ"] = "یہاں", ["कहाँ"] = "کہاں",
        ["जहाँ"] = "جہاں", ["जहां"] = "جہاں", ["वहां"] = "وہاں", ["यहां"] = "یہاں", ["कहां"] = "کہاں", ["तुम्हें"] = "تمہیں", ["तुम्हारा"] = "تمہارا", ["हमें"] = "ہمیں",
        ["गए"] = "گئے", ["गई"] = "گئی", ["गया"] = "گیا", ["गयी"] = "گئی", ["हुआ"] = "ہوا", ["हुई"] = "ہوئی", ["हुए"] = "ہوئے", ["आओ"] = "آؤ", ["जाओ"] = "جاؤ",
        ["खुशी"] = "خوشی",
        ["दीवाना"] = "دیوانہ", ["दीवानी"] = "دیوانی", ["दीवाने"] = "دیوانے", ["दिवाना"] = "دیوانہ", ["दिवाने"] = "دیوانے", ["दीवानगी"] = "دیوانگی",
        ["चेहरा"] = "چہرہ", ["चेहरे"] = "چہرے", ["चाहिए"] = "چاہیے", ["चाहिये"] = "چاہیے", ["चाहे"] = "چاہے", ["चाहत"] = "چاہت", ["चाहता"] = "چاہتا", ["चाहती"] = "چاہتی",
        ["सहारा"] = "سہارا", ["बहार"] = "بہار", ["बहारें"] = "بہاریں", ["शहर"] = "شہر", ["ज़हर"] = "زہر", ["क़हर"] = "قہر", ["लहर"] = "لہر", ["सफ़र"] = "سفر", ["सफर"] = "سفر",
        ["खुश"] = "خوش",
        ["ख़ुशी"] = "خوشی",
        ["ख़ुश"] = "خوش",
        ["खुशबू"] = "خوشبو",
        ["ख़ुशबू"] = "خوشبو",
        ["खुदा"] = "خدا",
        ["ख़ुदा"] = "خدا",
        ["खुद"] = "خود",
        ["ख़ुद"] = "خود",
        ["खबर"] = "خبر",
        ["ख़बर"] = "خبر",
        ["खयाल"] = "خیال",
        ["ख़याल"] = "خیال",
        ["ख्याल"] = "خیال",
        ["ख़्याल"] = "خیال",
        ["खैर"] = "خیر",
        ["ख़ैर"] = "خیر",
        ["खामोश"] = "خاموش",
        ["ख़ामोश"] = "خاموش",
        ["खामोशी"] = "خاموشی",
        ["ख़ामोशी"] = "خاموشی",
        ["खास"] = "خاص",
        ["ख़ास"] = "خاص",
        ["ज़िद"] = "ضد",
        ["ज़िद्द"] = "ضد",
        ["जिद"] = "ضد",
        ["ज़रा"] = "ذرا",
        ["ज़रूर"] = "ضرور",
        ["जरूर"] = "ضرور",
        ["ज़माना"] = "زمانہ",
        ["जमाना"] = "زمانہ",
        ["ज़मीन"] = "زمین",
        ["जमीन"] = "زمین",
        ["आसमान"] = "آسمان",
        ["दुनिया"] = "دنیا",
        ["क़सम"] = "قسم",
        ["कसम"] = "قسم",
        ["क़रीब"] = "قریب",
        ["करीब"] = "قریب",
        ["सहारा"] = "سہارا",
        ["तन्हा"] = "تنہا",
        ["तन्हाई"] = "تنہائی",
        ["फ़ासला"] = "فاصلہ",
        ["फ़ासले"] = "فاصلے",
        ["फासले"] = "فاصلے",
        ["ज़ख़्म"] = "زخم",
        ["ज़ख्म"] = "زخم",
        ["ज़ख़्मों"] = "زخموں",
        ["दर्द"] = "درد",
        ["सुकून"] = "سکون",
        ["सुकूं"] = "سکوں",
        ["ज़ुबां"] = "زباں",
        ["ज़ुबान"] = "زبان",
        ["बारिश"] = "بارش",
        ["तलाश"] = "تلاش",
        ["नशा"] = "نشہ",
        ["शराब"] = "شراب",
        ["ग़लत"] = "غلط",
        ["गलत"] = "غلط",
        ["मंज़िल"] = "منزل",
        ["मंजिल"] = "منزل",
        ["मुसाफ़िर"] = "مسافر",
        ["मुसाफिर"] = "مسافر",
        ["उम्र"] = "عمر",
        ["ज़ालिम"] = "ظالم",
        ["जालिम"] = "ظالم",
        ["रब"] = "رب",
        ["सनम"] = "صنم",
        ["ख़्वाहिश"] = "خواہش",
        ["ख्वाहिश"] = "خواہش",
        ["ख्वाब"] = "خواب",
        ["ख़ूबसूरत"] = "خوبصورت",
        ["खूबसूरत"] = "خوبصورت",
        ["ख़ूब"] = "خوب",
        ["खूब"] = "خوب",
        ["न"] = "نہ",
        ["ज़ख़्मी"] = "زخمی",
        ["ज़िक्र"] = "ذکر",
        ["जिक्र"] = "ذکر",
        ["क़िस्मत"] = "قسمت",
        ["किस्मत"] = "قسمت",
        ["क़ातिल"] = "قاتل",
        ["कातिल"] = "قاتل",
        ["बेवफ़ा"] = "بے وفا",
        ["बेवफा"] = "بے وفا",
        ["वफ़ा"] = "وفا",
        ["वफा"] = "وفا",
        ["ज़िंदा"] = "زندہ",
        ["जिंदा"] = "زندہ",
        ["ज़िन्दा"] = "زندہ",
    });

    private static Dictionary<string, string> Normalised(Dictionary<string, string> raw)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> kv in raw) d[kv.Key.Normalize(NormalizationForm.FormC)] = kv.Value;
        return d;
    }

    private static readonly Dictionary<string, string> RomanWords = Normalised(new Dictionary<string, string>
    {
        ["में"] = "mein", ["मैं"] = "main", ["है"] = "hai", ["हैं"] = "hain", ["यह"] = "yeh", ["ये"] = "ye", ["वो"] = "woh", ["वह"] = "woh", ["कि"] = "ki", ["और"] = "aur",
        ["इश्क़"] = "ishq", ["इश्क"] = "ishq", ["मोहब्बत"] = "mohabbat", ["मुहब्बत"] = "muhabbat", ["ज़िन्दगी"] = "zindagi", ["ज़िंदगी"] = "zindagi",
        ["क्या"] = "kya", ["क्यों"] = "kyun", ["कौन"] = "kaun", ["कोई"] = "koi", ["कुछ"] = "kuch", ["नहीं"] = "nahin", ["तू"] = "tu", ["तो"] = "to",
        ["मेरा"] = "mera", ["मेरी"] = "meri", ["मेरे"] = "mere", ["तेरा"] = "tera", ["तेरी"] = "teri", ["तेरे"] = "tere", ["हूँ"] = "hoon", ["हूं"] = "hoon",
        ["तुम"] = "tum", ["हम"] = "hum", ["का"] = "ka", ["की"] = "ki", ["के"] = "ke", ["को"] = "ko", ["से"] = "se", ["ना"] = "na", ["भी"] = "bhi", ["ही"] = "hi", ["जो"] = "jo",
    });

    private static readonly Dictionary<char, string> UrduInitial = new()
    {
        ['अ'] = "ا", ['आ'] = "آ", ['इ'] = "ا", ['ई'] = "ای", ['उ'] = "ا", ['ऊ'] = "او", ['ऋ'] = "ر", ['ए'] = "ای", ['ऐ'] = "ای", ['ओ'] = "او", ['औ'] = "او", ['ऑ'] = "آ",
    };

    private static readonly Dictionary<char, string> UrduInner = new()
    {
        ['अ'] = "ا", ['आ'] = "ا", ['इ'] = "ئ", ['ई'] = "ئی", ['उ'] = "و", ['ऊ'] = "و", ['ऋ'] = "ر", ['ओ'] = "و", ['औ'] = "و", ['ऑ'] = "ا",
    };

    private static readonly Dictionary<char, string> RomanVowel = new()
    {
        ['अ'] = "a", ['आ'] = "aa", ['इ'] = "i", ['ई'] = "i", ['उ'] = "u", ['ऊ'] = "u", ['ऋ'] = "ri", ['ए'] = "e", ['ऐ'] = "ai", ['ओ'] = "o", ['औ'] = "au", ['ऑ'] = "o",
        ['ा'] = "aa", ['ि'] = "i", ['ी'] = "i", ['ु'] = "u", ['ू'] = "u", ['े'] = "e", ['ै'] = "ai", ['ो'] = "o", ['ौ'] = "au", ['ॉ'] = "o", ['ृ'] = "ri",
    };

    private static bool IsWordChar(char c) => (c >= 'ऀ' && c <= 'ॿ' && c != '।' && c != '॥');

    private static bool IsCons(char c) => UrduCons.ContainsKey(c);

    public static string ToUrdu(string text) => Walk(text, ToUrduWord, UrduPunct);

    public static string ToRoman(string text) => Walk(text, ToRomanWord, null);

    private static char UrduPunct(char c) => c switch
    {
        ',' => '،', '?' => '؟', ';' => '؛', '।' => '۔', '॥' => '۔',
        '०' => '۰', '१' => '۱', '२' => '۲', '३' => '۳', '४' => '۴', '५' => '۵', '६' => '۶', '७' => '۷', '८' => '۸', '९' => '۹',
        _ => c,
    };

    private static string Walk(string text, Func<string, string> word, Func<char, char>? punct)
    {
        string s = text.Normalize(NormalizationForm.FormC); // pre-combined nukta letters become letter + nukta
        var sb = new StringBuilder(s.Length * 2);
        int i = 0;
        while (i < s.Length)
        {
            if (IsWordChar(s[i]) && !(s[i] >= '०' && s[i] <= '९'))
            {
                int j = i;
                while (j < s.Length && IsWordChar(s[j]) && !(s[j] >= '०' && s[j] <= '९')) j++;
                sb.Append(word(s[i..j]));
                i = j;
            }
            else
            {
                sb.Append(punct is null ? (s[i] == '।' || s[i] == '॥' ? '.' : DigitToLatin(s[i])) : punct(s[i]));
                i++;
            }
        }

        return sb.ToString();
    }

    private static char DigitToLatin(char c) => c >= '०' && c <= '९' ? (char)('0' + (c - '०')) : c;

    // ---------- Urdu script ----------

    private static string ToUrduWord(string w)
    {
        if (UrduWords.TryGetValue(w, out string? known)) return known;
        var sb = new StringBuilder(w.Length + 4);
        int n = w.Length;
        for (int i = 0; i < n; i++)
        {
            char c = w[i];
            if (UrduCons.TryGetValue(c, out string? u))
            {
                bool nukta = i + 1 < n && w[i + 1] == Nukta;
                if (nukta)
                {
                    if (UrduNukta.TryGetValue(c, out string? nu)) u = nu;
                    i++;
                }

                // C + halant + the same C: a doubled consonant is written once with a shadda.
                if (i + 2 < n && w[i + 1] == Halant && w[i + 2] == c && (!(i + 3 < n) || w[i + 3] != Nukta || nukta))
                {
                    sb.Append(u).Append(Shadda);
                    i += 2;
                    if (i + 1 < n && w[i + 1] == Nukta) i++;
                    continue;
                }

                sb.Append(u);
                continue;
            }

            bool last = i == n - 1;
            switch (c)
            {
                case Halant:
                case Nukta:
                case 'ि':
                case 'ु':
                case 'ृ':
                    break; // short vowels and the "no vowel" mark are not written in Urdu
                case 'ा':
                case 'ॉ':
                    sb.Append('ا');
                    break;
                case 'ी':
                    sb.Append('ی');
                    break;
                case 'ू':
                case 'ो':
                case 'ौ':
                    sb.Append('و');
                    break;
                case 'े':
                case 'ै':
                    sb.Append(last ? 'ے' : 'ی');
                    break;
                case Anusvara:
                case Chandrabindu:
                    sb.Append(i + 1 < n && IsCons(w[i + 1]) ? 'ن' : 'ں');
                    break;
                case Visarga:
                    sb.Append('ہ');
                    break;
                default:
                    if (UrduInitial.ContainsKey(c))
                    {
                        if (sb.Length == 0) sb.Append(UrduInitial[c]);
                        else if (c == 'ए' || c == 'ऐ') sb.Append(last ? "ئے" : "ئی");
                        else sb.Append(UrduInner.TryGetValue(c, out string? inner) ? inner : "ا");
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        return sb.ToString();
    }

    // ---------- Roman ----------

    private sealed class Unit
    {
        public string Consonant = "";
        public string Vowel = "";
        public bool Inherent;   // consonant with no written vowel: carries a short "a" unless Hindi drops it
        public bool Cluster;    // followed by a halant: no vowel at all
        public bool Nasal;
        public bool NasalFinal;
        public bool IsVowelOnly;
    }

    private static string ToRomanWord(string w)
    {
        if (RomanWords.TryGetValue(w, out string? known)) return known;
        var units = new List<Unit>();
        int n = w.Length;
        for (int i = 0; i < n; i++)
        {
            char c = w[i];
            if (RomanCons.TryGetValue(c, out string? r))
            {
                bool nukta = i + 1 < n && w[i + 1] == Nukta;
                if (nukta)
                {
                    if (RomanNukta.TryGetValue(c, out string? nr)) r = nr;
                    i++;
                }

                units.Add(new Unit { Consonant = r, Inherent = true });
                continue;
            }

            Unit? prev = units.Count > 0 ? units[^1] : null;
            switch (c)
            {
                case Halant:
                    if (prev is not null && prev.Inherent) { prev.Inherent = false; prev.Cluster = true; }
                    break;
                case Nukta:
                    break;
                case Anusvara:
                case Chandrabindu:
                    if (prev is not null) prev.Nasal = true;
                    break;
                case Visarga:
                    if (prev is not null) prev.Vowel += "h";
                    break;
                default:
                    if (RomanVowel.TryGetValue(c, out string? v))
                    {
                        bool matra = c >= 'ा' && c <= 'ौ' || c == 'ॉ' || c == 'ृ';
                        if (matra && prev is not null && !prev.IsVowelOnly && prev.Vowel.Length == 0)
                        {
                            bool wordEnd = i == n - 1;
                            prev.Vowel = c == 'ा' && wordEnd ? "a" : v;
                            prev.Inherent = false;
                            prev.Cluster = false;
                        }
                        else
                        {
                            units.Add(new Unit { Vowel = v, IsVowelOnly = true });
                        }
                    }

                    break;
            }
        }

        // Hindi drops the inherent "a" at the end of a word and, in longer words, when it sits between a syllable and another syllable with a vowel.
        for (int k = 0; k < units.Count; k++)
        {
            Unit u = units[k];
            if (!u.Inherent) continue;
            bool lastUnit = k == units.Count - 1;
            if (lastUnit)
            {
                u.Inherent = false; // dil, kamal
                continue;
            }

            Unit before = k > 0 ? units[k - 1] : null!;
            Unit after = units[k + 1];
            bool beforeHasVowel = k > 0 && (before.Vowel.Length > 0 || before.Inherent) && !before.Nasal && !before.Cluster;
            bool afterHasVowel = after.Vowel.Length > 0 || (after.Inherent && k + 1 != units.Count - 1);
            if (k > 0 && beforeHasVowel && afterHasVowel) u.Inherent = false; // sapna, kahna
        }

        var sb = new StringBuilder();
        for (int k = 0; k < units.Count; k++)
        {
            Unit u = units[k];
            sb.Append(u.Consonant);
            sb.Append(u.Inherent ? "a" : u.Vowel);
            if (u.Nasal)
            {
                bool labialNext = k + 1 < units.Count && units[k + 1].Consonant.Length > 0 && "pbm".IndexOf(units[k + 1].Consonant[0]) >= 0;
                sb.Append(labialNext ? "m" : "n");
            }
        }

        return sb.ToString();
    }
}

/// <summary>
/// Roman Hindi/Urdu to Urdu script, and Urdu script to Roman. Both are best-effort readings: Roman spelling is not standardised and Urdu leaves short
/// vowels unwritten. Very common words come from a table (so the grammar words are always right); other words follow sound rules.
/// </summary>
internal static class UrduRoman
{
    private static readonly Dictionary<string, string> RomanToUrduWords = new(StringComparer.Ordinal)
    {
        ["hai"] = "ہے", ["hain"] = "ہیں", ["hoon"] = "ہوں", ["hun"] = "ہوں", ["ho"] = "ہو", ["hum"] = "ہم", ["main"] = "میں", ["mein"] = "میں", ["mai"] = "میں",
        ["nahi"] = "نہیں", ["nahin"] = "نہیں", ["nahee"] = "نہیں", ["mera"] = "میرا", ["meri"] = "میری", ["mere"] = "میرے", ["tera"] = "تیرا", ["teri"] = "تیری", ["tere"] = "تیرے",
        ["tum"] = "تم", ["tu"] = "تو", ["to"] = "تو", ["tumhe"] = "تمہیں", ["tumhein"] = "تمہیں", ["tumko"] = "تم کو", ["humein"] = "ہمیں", ["tumse"] = "تم سے", ["tujhse"] = "تجھ سے",
        ["tujhe"] = "تجھے", ["mujhe"] = "مجھے", ["mujhko"] = "مجھ کو", ["tujhko"] = "تجھ کو", ["usse"] = "اس سے", ["isse"] = "اس سے",
        ["ka"] = "کا", ["ki"] = "کی", ["ke"] = "کے", ["ko"] = "کو", ["se"] = "سے", ["ne"] = "نے", ["par"] = "پر", ["pe"] = "پہ", ["na"] = "نا", ["bhi"] = "بھی", ["hi"] = "ہی",
        ["jo"] = "جو", ["aur"] = "اور", ["ya"] = "یا", ["ye"] = "یہ", ["yeh"] = "یہ", ["woh"] = "وہ", ["wo"] = "وہ", ["vo"] = "وہ", ["kya"] = "کیا", ["kyun"] = "کیوں", ["kyu"] = "کیوں",
        ["kab"] = "کب", ["kaun"] = "کون", ["koi"] = "کوئی", ["kuch"] = "کچھ", ["kahan"] = "کہاں", ["yahan"] = "یہاں", ["wahan"] = "وہاں", ["jahan"] = "جہاں", ["kaise"] = "کیسے", ["kaisa"] = "کیسا",
        ["dil"] = "دل", ["pyar"] = "پیار", ["pyaar"] = "پیار", ["ishq"] = "عشق", ["ishk"] = "عشق", ["mohabbat"] = "محبت", ["muhabbat"] = "محبت", ["zindagi"] = "زندگی",
        ["jaan"] = "جان", ["jaana"] = "جانا", ["jana"] = "جانا", ["raat"] = "رات", ["din"] = "دن", ["aaj"] = "آج", ["kal"] = "کل", ["abhi"] = "ابھی", ["kabhi"] = "کبھی", ["phir"] = "پھر",
        ["jab"] = "جب", ["tab"] = "تب", ["sab"] = "سب", ["bas"] = "بس", ["yaad"] = "یاد", ["yaar"] = "یار", ["yaara"] = "یارا", ["khuda"] = "خدا", ["rab"] = "رب", ["dua"] = "دعا",
        ["duniya"] = "دنیا", ["saath"] = "ساتھ", ["sath"] = "ساتھ", ["sanam"] = "صنم", ["sajna"] = "سجنا", ["sajan"] = "سجن", ["nazar"] = "نظر", ["khwab"] = "خواب", ["sapna"] = "سپنا",
        ["sapne"] = "سپنے", ["aankhon"] = "آنکھوں", ["aankhein"] = "آنکھیں", ["ankhen"] = "آنکھیں", ["dard"] = "درد", ["gham"] = "غم", ["wafa"] = "وفا", ["bewafa"] = "بے وفا",
        ["intezaar"] = "انتظار", ["intezar"] = "انتظار", ["baarish"] = "بارش", ["chaand"] = "چاند", ["chand"] = "چاند", ["raha"] = "رہا", ["rahi"] = "رہی", ["rahe"] = "رہے",
        ["gaya"] = "گیا", ["gayi"] = "گئی", ["gaye"] = "گئے", ["tha"] = "تھا", ["thi"] = "تھی", ["the"] = "تھے", ["lekin"] = "لیکن", ["magar"] = "مگر", ["agar"] = "اگر",
        ["kar"] = "کر", ["karna"] = "کرنا", ["karo"] = "کرو", ["aa"] = "آ", ["aao"] = "آؤ", ["jao"] = "جاؤ", ["bin"] = "بن", ["bina"] = "بنا", ["sirf"] = "صرف", ["bahut"] = "بہت",
        ["accha"] = "اچھا", ["achha"] = "اچھا", ["mil"] = "مل", ["mile"] = "ملے", ["mila"] = "ملا", ["lagta"] = "لگتا", ["lage"] = "لگے", ["khud"] = "خود", ["apna"] = "اپنا", ["apne"] = "اپنے",
        ["deewana"] = "دیوانہ", ["diwana"] = "دیوانہ", ["deewani"] = "دیوانی", ["deewane"] = "دیوانے", ["chahiye"] = "چاہیے", ["chahie"] = "چاہیے", ["chahat"] = "چاہت",
        ["chehra"] = "چہرہ", ["chehre"] = "چہرے", ["khushi"] = "خوشی", ["khush"] = "خوش", ["khushboo"] = "خوشبو", ["safar"] = "سفر", ["shehar"] = "شہر", ["sahara"] = "سہارا", ["bahar"] = "بہار",
        ["sunn"] = "سن", ["sun"] = "سن", ["dekho"] = "دیکھو", ["dekha"] = "دیکھا", ["bol"] = "بول", ["bolo"] = "بولو", ["chal"] = "چل", ["chalo"] = "چلو", ["rehna"] = "رہنا", ["rehne"] = "رہنے",
    };

    private static readonly Dictionary<string, string> UrduToRomanWords = BuildReverse();

    private static Dictionary<string, string> BuildReverse()
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        // The first Roman spelling in the table for each Urdu word is the one shown.
        foreach (KeyValuePair<string, string> kv in RomanToUrduWords)
        {
            if (kv.Value.Contains(' ')) continue;
            if (!d.ContainsKey(kv.Value)) d[kv.Value] = kv.Key;
        }

        d["ہے"] = "hai";
        d["ہیں"] = "hain";
        d["میں"] = "main";
        d["نہیں"] = "nahin";
        d["پیار"] = "pyaar";
        d["عشق"] = "ishq";
        d["محبت"] = "mohabbat";
        d["یہ"] = "yeh";
        d["وہ"] = "woh";
        d["کہ"] = "ke";
        d["دعا"] = "dua";
        return d;
    }

    private static readonly (string Roman, string Urdu)[] Digraphs =
    {
        ("chh", "چھ"), ("ch", "چ"), ("kh", "کھ"), ("gh", "گھ"), ("th", "تھ"), ("dh", "دھ"), ("bh", "بھ"), ("ph", "پھ"), ("jh", "جھ"), ("sh", "ش"), ("zh", "ژ"),
    };

    private static readonly Dictionary<char, string> RomanSingles = new()
    {
        ['b'] = "ب", ['c'] = "ک", ['d'] = "د", ['f'] = "ف", ['g'] = "گ", ['h'] = "ہ", ['j'] = "ج", ['k'] = "ک", ['l'] = "ل", ['m'] = "م", ['n'] = "ن", ['p'] = "پ",
        ['q'] = "ق", ['r'] = "ر", ['s'] = "س", ['t'] = "ت", ['v'] = "و", ['w'] = "و", ['x'] = "کس", ['y'] = "ی", ['z'] = "ز",
    };

    private static readonly Regex Word = new(@"[A-Za-z']+", RegexOptions.Compiled);

    public static string ToUrdu(string line)
    {
        string result = Word.Replace(line, m => RomanWordToUrdu(m.Value.ToLowerInvariant().Replace("'", "")));
        return result.Replace(',', '،').Replace('?', '؟').Replace(';', '؛');
    }

    private static bool IsVowel(char c) => c is 'a' or 'e' or 'i' or 'o' or 'u';

    private static string RomanWordToUrdu(string w)
    {
        if (w.Length == 0) return "";
        if (RomanToUrduWords.TryGetValue(w, out string? known)) return known;
        var sb = new StringBuilder();
        int i = 0;
        while (i < w.Length)
        {
            string rest = w[i..];
            bool atStart = sb.Length == 0;
            bool matched = false;
            foreach ((string roman, string urdu) in Digraphs)
            {
                if (rest.StartsWith(roman, StringComparison.Ordinal))
                {
                    sb.Append(urdu);
                    i += roman.Length;
                    matched = true;
                    break;
                }
            }

            if (matched) continue;
            char c = w[i];
            char next = i + 1 < w.Length ? w[i + 1] : '\0';
            bool last = i == w.Length - 1;
            if (!IsVowel(c))
            {
                sb.Append(RomanSingles.TryGetValue(c, out string? s) ? s : c.ToString());
                // a final "n" after a vowel sound is the nasal "ں" (hain, main, kahin)
                if (c == 'n' && last && sb.Length >= 2 && (sb[sb.Length - 2] == 'ی' || sb[sb.Length - 2] == 'و'))
                {
                    sb.Length--;
                    sb.Append('ں');
                }

                i++;
                continue;
            }

            // vowels
            string pair = c.ToString() + next;
            if (pair is "aa")
            {
                sb.Append(atStart ? "آ" : "ا");
                i += 2;
            }
            else if (pair is "ee" or "ii")
            {
                sb.Append(atStart ? "ای" : "ی");
                i += 2;
            }
            else if (pair is "oo" or "uu")
            {
                sb.Append(atStart ? "او" : "و");
                i += 2;
            }
            else if (pair is "ai" or "ay" or "ae")
            {
                sb.Append(atStart ? "ای" : "ی");
                i += 2;
            }
            else if (pair is "au" or "aw")
            {
                sb.Append(atStart ? "او" : "و");
                i += 2;
            }
            else
            {
                switch (c)
                {
                    case 'a':
                        if (atStart || last) sb.Append('ا'); // medial short "a" is not written
                        break;
                    case 'e':
                        sb.Append(atStart ? "ای" : last ? "ے" : "ی");
                        break;
                    case 'i':
                        if (atStart) sb.Append('ا');
                        else if (last) sb.Append('ی');
                        break;
                    case 'o':
                        sb.Append(atStart ? "او" : "و");
                        break;
                    case 'u':
                        if (atStart) sb.Append('ا');
                        else if (last) sb.Append('و');
                        break;
                }

                i++;
            }
        }

        return sb.ToString();
    }

    private static readonly Dictionary<char, string> UrduLetters = new()
    {
        ['ب'] = "b", ['پ'] = "p", ['ت'] = "t", ['ٹ'] = "t", ['ث'] = "s", ['ج'] = "j", ['چ'] = "ch", ['ح'] = "h", ['خ'] = "kh", ['د'] = "d", ['ڈ'] = "d", ['ذ'] = "z",
        ['ر'] = "r", ['ڑ'] = "r", ['ز'] = "z", ['ژ'] = "zh", ['س'] = "s", ['ش'] = "sh", ['ص'] = "s", ['ض'] = "z", ['ط'] = "t", ['ظ'] = "z", ['غ'] = "gh", ['ف'] = "f",
        ['ق'] = "q", ['ک'] = "k", ['گ'] = "g", ['ل'] = "l", ['م'] = "m", ['ن'] = "n", ['ں'] = "n", ['ہ'] = "h", ['ھ'] = "h", ['ء'] = "", ['ع'] = "a", ['ۃ'] = "t",
    };

    private static readonly Regex UrduWord = new(@"[؀-ۿݐ-ݿ]+", RegexOptions.Compiled);

    public static string ToRoman(string line)
    {
        string result = UrduWord.Replace(line, m => UrduWordToRoman(m.Value));
        return result.Replace('،', ',').Replace('؟', '?').Replace('؛', ';').Replace('۔', '.');
    }

    private static bool IsUrduConsonant(char c) => UrduLetters.ContainsKey(c) && c != 'ع' && c != 'ء';

    private static string UrduWordToRoman(string w)
    {
        string clean = w.Replace("ّ", "").Replace("َ", "").Replace("ِ", "").Replace("ُ", "");
        if (UrduToRomanWords.TryGetValue(clean, out string? known)) return known;
        var sb = new StringBuilder();
        for (int i = 0; i < clean.Length; i++)
        {
            char c = clean[i];
            char prev = i > 0 ? clean[i - 1] : '\0';
            char next = i + 1 < clean.Length ? clean[i + 1] : '\0';
            bool first = i == 0, last = i == clean.Length - 1;
            if (UrduLetters.TryGetValue(c, out string? r))
            {
                // aspirates: a consonant followed by do-chashmi he is one sound (bh, kh): the he adds nothing
                if (c == 'ھ' && IsUrduConsonant(prev)) continue;
                sb.Append(r);
                bool nextIsConsonant = next != '\0' && IsUrduConsonant(next) && next != 'ھ';
                bool afterIsConsonant = IsUrduConsonant(c) && c != 'ں' && nextIsConsonant;
                if (afterIsConsonant && !last) sb.Append('a'); // two consonants side by side hide a short "a"
                continue;
            }

            switch (c)
            {
                case 'ا':
                    sb.Append(first ? "a" : "aa");
                    break;
                case 'آ':
                    sb.Append("aa");
                    break;
                case 'و':
                    sb.Append(first ? "o" : last ? "o" : "u");
                    break;
                case 'ی':
                    sb.Append(first ? "i" : last ? "i" : "ee");
                    break;
                case 'ے':
                    sb.Append('e');
                    break;
                case 'ئ':
                    sb.Append('i');
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        return sb.ToString();
    }
}
