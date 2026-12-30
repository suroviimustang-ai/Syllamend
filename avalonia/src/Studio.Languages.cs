using Avalonia.Controls;
using Avalonia.Controls.Templates;
using static SyllamendStudio.Ui;

namespace SyllamendStudio;

internal sealed partial class Studio
{
    // Codes match faster-whisper and the local model tokenizers. Keep the first
    // three indices stable for automatic detection and the two Vosk packs.
    private sealed record SpeechLanguage(string Code, string English, string Russian);

    private static readonly SpeechLanguage[] Spoken =
    [
        new("auto", "Auto", "Авто"),
        new("en", "English", "Английский"),
        new("ru", "Russian", "Русский"),
        new("af", "Afrikaans", "Африкаанс"),
        new("sq", "Albanian", "Албанский"),
        new("am", "Amharic", "Амхарский"),
        new("ar", "Arabic", "Арабский"),
        new("hy", "Armenian", "Армянский"),
        new("as", "Assamese", "Ассамский"),
        new("az", "Azerbaijani", "Азербайджанский"),
        new("ba", "Bashkir", "Башкирский"),
        new("eu", "Basque", "Баскский"),
        new("be", "Belarusian", "Белорусский"),
        new("bn", "Bengali", "Бенгальский"),
        new("bs", "Bosnian", "Боснийский"),
        new("br", "Breton", "Бретонский"),
        new("bg", "Bulgarian", "Болгарский"),
        new("my", "Burmese", "Бирманский"),
        new("ca", "Catalan", "Каталанский"),
        new("zh", "Chinese", "Китайский"),
        new("hr", "Croatian", "Хорватский"),
        new("cs", "Czech", "Чешский"),
        new("da", "Danish", "Датский"),
        new("nl", "Dutch", "Нидерландский"),
        new("et", "Estonian", "Эстонский"),
        new("fo", "Faroese", "Фарерский"),
        new("fi", "Finnish", "Финский"),
        new("fr", "French", "Французский"),
        new("gl", "Galician", "Галисийский"),
        new("ka", "Georgian", "Грузинский"),
        new("de", "German", "Немецкий"),
        new("el", "Greek", "Греческий"),
        new("gu", "Gujarati", "Гуджарати"),
        new("ht", "Haitian Creole", "Гаитянский креольский"),
        new("ha", "Hausa", "Хауса"),
        new("haw", "Hawaiian", "Гавайский"),
        new("he", "Hebrew", "Иврит"),
        new("hi", "Hindi", "Хинди"),
        new("hu", "Hungarian", "Венгерский"),
        new("is", "Icelandic", "Исландский"),
        new("id", "Indonesian", "Индонезийский"),
        new("it", "Italian", "Итальянский"),
        new("ja", "Japanese", "Японский"),
        new("jw", "Javanese", "Яванский"),
        new("kn", "Kannada", "Каннада"),
        new("kk", "Kazakh", "Казахский"),
        new("km", "Khmer", "Кхмерский"),
        new("ko", "Korean", "Корейский"),
        new("lo", "Lao", "Лаосский"),
        new("la", "Latin", "Латынь"),
        new("lv", "Latvian", "Латышский"),
        new("ln", "Lingala", "Лингала"),
        new("lt", "Lithuanian", "Литовский"),
        new("lb", "Luxembourgish", "Люксембургский"),
        new("mk", "Macedonian", "Македонский"),
        new("mg", "Malagasy", "Малагасийский"),
        new("ms", "Malay", "Малайский"),
        new("ml", "Malayalam", "Малаялам"),
        new("mt", "Maltese", "Мальтийский"),
        new("mi", "Māori", "Маори"),
        new("mr", "Marathi", "Маратхи"),
        new("mn", "Mongolian", "Монгольский"),
        new("ne", "Nepali", "Непальский"),
        new("no", "Norwegian", "Норвежский"),
        new("nn", "Norwegian Nynorsk", "Норвежский нюнорск"),
        new("oc", "Occitan", "Окситанский"),
        new("ps", "Pashto", "Пушту"),
        new("fa", "Persian", "Персидский"),
        new("pl", "Polish", "Польский"),
        new("pt", "Portuguese", "Португальский"),
        new("pa", "Punjabi", "Панджаби"),
        new("ro", "Romanian", "Румынский"),
        new("sa", "Sanskrit", "Санскрит"),
        new("sr", "Serbian", "Сербский"),
        new("sn", "Shona", "Шона"),
        new("sd", "Sindhi", "Синдхи"),
        new("si", "Sinhala", "Сингальский"),
        new("sk", "Slovak", "Словацкий"),
        new("sl", "Slovenian", "Словенский"),
        new("so", "Somali", "Сомалийский"),
        new("es", "Spanish", "Испанский"),
        new("su", "Sundanese", "Сунданский"),
        new("sw", "Swahili", "Суахили"),
        new("sv", "Swedish", "Шведский"),
        new("tl", "Tagalog", "Тагальский"),
        new("tg", "Tajik", "Таджикский"),
        new("ta", "Tamil", "Тамильский"),
        new("tt", "Tatar", "Татарский"),
        new("te", "Telugu", "Телугу"),
        new("th", "Thai", "Тайский"),
        new("bo", "Tibetan", "Тибетский"),
        new("tr", "Turkish", "Турецкий"),
        new("tk", "Turkmen", "Туркменский"),
        new("uk", "Ukrainian", "Украинский"),
        new("ur", "Urdu", "Урду"),
        new("uz", "Uzbek", "Узбекский"),
        new("vi", "Vietnamese", "Вьетнамский"),
        new("cy", "Welsh", "Валлийский"),
        new("yi", "Yiddish", "Идиш"),
        new("yo", "Yoruba", "Йоруба"),
        new("yue", "Cantonese", "Кантонский"),
    ];

    private static readonly string[] Languages = Spoken.Select(option => option.Code).ToArray();

    private static bool SupportsLanguage(string recognizer, string code) =>
        Languages.Contains(code) && (code != "yue" || recognizer == "large-v3-turbo");

    private ComboBox LanguageChoice()
    {
        var box = Combo([], -1, T("Spoken language", "Язык речи"), 89);
        string Name(SpeechLanguage item) => T(item.English, item.Russian);
        string Short(SpeechLanguage item) => item.Code == "auto" ? Name(item) : item.Code.ToUpperInvariant();
        box.MaxDropDownHeight = 320;
        box.ItemTemplate = new FuncDataTemplate<SpeechLanguage>((item, _) =>
            item == null ? new Border() : Columns("40,*", 8, Text(item.Code == "auto" ? "" : Short(item), 12, Mint),
                Text(Name(item))));
        box.SelectionBoxItemTemplate = new FuncDataTemplate<SpeechLanguage>((item, _) =>
            Text(item == null ? "" : Short(item)));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is SpeechLanguage item)
                Help(box, T("Spoken language · ", "Язык речи · ") + Name(item));
        };
        SyncLanguages(box, model, language);
        return box;
    }

    private static void SyncLanguages(ComboBox box, int recognizer, int selected)
    {
        bool turbo = recognizer == 2;
        if (box.ItemCount != Spoken.Length - (turbo ? 0 : 1))
            box.ItemsSource = turbo ? Spoken : Spoken[..^1];
        box.SelectedIndex = recognizer switch { 3 => 1, 4 => 2, 5 => 0, _ => selected };
    }
}
