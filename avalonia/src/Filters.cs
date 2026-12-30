namespace SyllamendStudio;

internal readonly record struct Caption(string En, string Ru)
{
    public string In(bool ru) => ru ? Ru : En;
}

internal sealed record Parameter(string Key, Caption Title, double Min, double Max, double Default,
    string Unit, double Increment, Caption Tip)
{
    public string Suffix(bool ru) => (Unit, ru) switch
    {
        ("Hz", true) => "Гц",
        ("ms", true) => "мс",
        _ => Unit
    };
}

internal sealed record Filter(string Id, Caption Name, string Tag, Caption Tip, params Parameter[] Parameters)
{
    public bool Normalizes => Id is "lufs" or "peak";
    public IEnumerable<Parameter> Controls => Normalizes ? Parameters : Parameters.Prepend(Filters.Strength);
}

// The public IDs and ranges mirror voxloom.processing and voxloom.effects.
internal static class Filters
{
    public static readonly Parameter Strength = new("strength", new("Strength", "Сила обработки"), 0, 100, 80, "%", 1,
        new("More applies a stronger effect. Lower it if words sound watery or consonants disappear. Zero bypasses this stage.",
            "Вправо — сильнее обработка. Если голос звучит как под водой или пропадают согласные, уменьшите значение. Ноль пропускает этап."));
    public static readonly Parameter Threshold = new("threshold", new("Speech threshold", "Порог речи"), .1, .95, .5, "", .01,
        new("Lower to find whispers. Raise to reject more background noise. Start at 0.50.",
            "Уменьшите, чтобы найти шёпот. Увеличьте, если шум часто принимается за речь. Начните с 0,50."));
    public static readonly Parameter Silence = new("silence", new("Pause", "Пауза"), 100, 3000, 350, "ms", 1,
        new("A longer pause joins nearby words into fewer, longer phrases. Reduce it to split more often. Audio stays intact.",
            "Длиннее — соседние слова объединяются в реплики. Короче — больше отдельных фрагментов. Паузы в звуке сохраняются."));

    public static readonly Filter[] All =
    [
        new("deepfilter", new("DeepFilterNet3", "DeepFilterNet3"), "DF3",
            new("Neural speech cleanup for varied backgrounds. Listen for missing quiet words in Δ. Requires the local model.",
                "Нейросетевая очистка речи от меняющегося фона. Проверьте в Δ, сохранились ли тихие слова. Требуется локальная модель.")),
        new("spectral", new("Spectral Gate", "Spectral Gate"), "Gate",
            new("Suppresses hiss and steady noise. Try automatic estimation first or capture a pause without speech.",
                "Приглушает шипение и ровный шум. Начните с автоматической оценки или выберите паузу без речи как образец фона.")),
        new("rnnoise", new("RNNoise", "RNNoise"), "RNNoise",
            new("Reduces noise in conversations. Lower the strength if quiet speech or background music disappears.",
                "Подавляет шум в разговорах. Если пропадает тихая речь или фоновая музыка, уменьшите силу обработки.")),
        new("dsp", new("Harmonic notch", "Режекторный фильтр"), "Notch",
            new("Removes a hum and its harmonics with narrow notches. Tune the first notch to the hum you hear.",
                "Убирает гул и его гармоники узкими полосами. Настройте первую полосу на частоту слышимого гула."),
            new("hum_frequency", new("Fundamental", "Основная частота"), 20, 1000, 50, "Hz", .1,
                new("Higher shifts every notch up in frequency. Try 50 or 60 Hz for mains hum. This adjusts tuning, not strength.",
                    "Вправо — все полосы смещаются выше по частоте. Для сетевого гула попробуйте 50 или 60 Гц. Сила подавления задаётся отдельно.")),
            new("hum_harmonics", new("Harmonics", "Число гармоник"), 1, 32, 6, "", 1,
                new("Includes the fundamental. Three at 60 Hz removes 60, 120 and 180 Hz. More can thin the voice. Frequencies above Nyquist are skipped.",
                    "Включая основную частоту. При 60 Гц и трёх гармониках подавляются 60, 120 и 180 Гц. Лишние полосы могут обеднить голос.")),
            new("low_cut", new("Low cut", "Срез низких частот"), 0, 300, 70, "Hz", .1,
                new("Raise to remove rumble. Lower to keep bass in the voice. Start at 70 Hz, or use zero to turn it off.",
                    "Повышайте, чтобы убрать рокот. Понижайте, чтобы сохранить низкие частоты голоса. Начните с 70 Гц. Ноль отключает срез."))),
        new("speech_eq", new("Speech equalizer", "Речевой эквалайзер"), "EQ",
            new("Balance low mids, consonants and treble. Compare the voice before and after at similar levels.",
                "Настройте тембр голоса, чёткость согласных и высокие частоты. Сравните версии при одинаковой громкости."),
            new("body", new("Body · 320 Hz", "Тембр · 320 Гц"), -9, 6, -3, "dB", .1,
                new("Left reduces a boomy, boxy sound. Right adds warmth. Too much cut makes speech thin.",
                    "Влево — меньше гулкости и эффекта «бочки». Вправо — более тёплый голос. Сильное ослабление делает голос тонким.")),
            new("clarity", new("Clarity · 3 kHz", "Чёткость · 3 кГц"), -6, 6, 3, "dB", .1,
                new("Raise for clearer consonants, lower to soften harshness. Boosting may also bring out noise.",
                    "Вправо — отчётливее согласные, влево — меньше резкости. При усилении может стать заметнее шум.")),
            new("treble", new("Treble · 8 kHz", "Верх · 8 кГц"), -9, 3, -3, "dB", .1,
                new("Lower to soften hiss, raise to brighten speech. This band is skipped at sample rates up to 16 kHz.",
                    "Влево — меньше шипения, вправо — ярче голос. При частоте дискретизации до 16 кГц включительно полоса пропускается."))),
        new("leveler", new("Speech leveler", "Выравнивание речи"), "Level",
            new("Brings up quiet passages. Clean the background first so the leveler does not bring up noise as well.",
                "Делает тихие реплики громче. Сначала уберите фоновый шум, иначе он тоже может усилиться."),
            new("gain", new("Maximum boost", "Предел усиления"), 0, 18, 9, "dB", .1,
                new("Higher makes quiet words louder but may also raise background noise. Start at 9 dB.",
                    "Вправо — громче тихие слова, но может усилиться фон. Начните с 9 дБ.")),
            new("floor", new("Noise floor", "Порог шума"), -70, -25, -50, "dBFS", .1,
                new("Below this level nothing is boosted. Raise to avoid boosting noise, lower to include whispers.",
                    "Сигнал ниже порога не усиливается. Повысьте порог, чтобы сохранить тихий фон. Понизьте, чтобы усилить шёпот."))),
        new("declick", new("Remove clicks", "Удаление щелчков"), "Click",
            new("Interpolates short impulsive clicks. Check that the attacks of consonants still sound natural.",
                "Восстанавливает участки с короткими щелчками. Проверьте, сохранились ли начала согласных."),
            new Parameter("threshold", new("Click threshold", "Порог щелчков"), 1, 10, 3, "", .1,
                new("Lower catches more clicks but may affect consonants. Raise to fix only strong clicks. Start at 3.",
                    "Влево — больше найденных щелчков, но могут пострадать согласные. Вправо — только сильные щелчки. Начните с 3."))),
        new("deesser", new("De-esser", "Деэссер"), "De-ess",
            new("Softens sharp S and SH sounds. Excessive reduction can make speech sound muffled.",
                "Смягчает резкие «с» и «ш». Слишком сильное подавление делает речь глухой."),
            new("intensity", new("Sensitivity", "Чувствительность"), 0, 100, 30, "%", .1,
                new("Raise to detect more sibilants. Lower if ordinary consonants become dull.",
                    "Повышайте, чтобы чаще обнаруживать свистящие звуки. Понижайте, если глохнут обычные согласные.")),
            new("ducking", new("Treble reduction", "Ослабление верха"), 0, 100, 40, "%", .1,
                new("Higher removes more treble during a sibilant. Lower for a more natural, brighter voice.",
                    "Вправо — сильнее ослабление высоких частот на свистящих звуках. Влево — более яркий голос."))),
        new("softgate", new("Pause expander", "Экспандер пауз"), "Exp",
            new("Makes quiet passages softer without cutting them to silence. Protect whispers and word endings.",
                "Плавно приглушает тихие участки, сохраняя фон. Следите за шёпотом и окончаниями слов."),
            new("threshold", new("Pause threshold", "Порог паузы"), -70, -15, -45, "dBFS", .1,
                new("Raise to attenuate more background. Lower to preserve quiet words.",
                    "Поднимите, чтобы охватить больше фонового шума. Опустите, чтобы сохранить тихие слова.")),
            new("reduction", new("Maximum cut", "Глубина снижения"), 0, 30, 9, "dB", .1,
                new("Higher makes pauses quieter. Reduce if the background changes too abruptly.",
                    "Вправо — тише паузы. Влево — мягче переходы, если фон пропадает слишком резко."))),
        new("declip", new("Repair clipping", "Коррекция клиппинга"), "Clip",
            new("Experimental repair of flattened peaks. Try only on clipped passages. Lost detail cannot be fully recovered.",
                "Экспериментальное восстановление срезанных пиков. Используйте на перегруженных фрагментах. Точное восстановление не гарантировано.")),
        new("lufs", new("Loudness · LUFS", "Громкость · LUFS"), "LUFS",
            new("Sets integrated loudness for listening. Needs at least 0.4 seconds and up to five selected channels.",
                "Выравнивает общую громкость для прослушивания. Требуется от 0,4 секунды и не более пяти выбранных каналов."),
            new Parameter("target", new("Target loudness", "Громкость"), -36, -1, -16, "LUFS", .1,
                new("Closer to zero is louder. Try −16 LUFS for speech. The peak limiter and gain limits may prevent reaching the target.",
                    "Ближе к нулю — громче. Начните с −16 LUFS. Ограничение пиков и усиления может помешать достижению цели."))),
        new("peak", new("Peak · dBFS", "Пиковый уровень"), "Peak",
            new("Sets the highest sample level. Selected channels share one gain to preserve their balance.",
                "Задаёт уровень максимального отсчёта. Усиление одинаково для выбранных каналов, их баланс сохраняется."),
            new Parameter("target", new("Target peak", "Пиковый уровень"), -36, -1, -1, "dBFS", .1,
                new("Move toward zero for louder audio. Start at −1 dBFS. Gain is limited to +24 dB.",
                    "Сдвигайте к нулю, чтобы получить более громкую запись. Начните с −1 dBFS. Усиление ограничено +24 дБ.")))
    ];

    public static Filter Get(string id) => All.First(f => f.Id == id);

    public static readonly Caption[] Presets =
    [
        new("Gentle speech cleanup", "Бережная очистка речи"),
        new("Mains hum · 50 Hz", "Сетевой гул · 50 Гц"),
        new("Speech with clicks", "Речь со щелчками")
    ];

    public static Stage[] Preset(int index)
    {
        static Stage Step(string id, double amount) => new Stage(Get(id)).With("strength", amount);
        return index switch
        {
            0 => [Step("spectral", 45), Step("speech_eq", 50), Step("leveler", 70)],
            1 => [Step("dsp", 80), Step("spectral", 40), Step("leveler", 70)],
            2 => [Step("declick", 80), Step("spectral", 35), Step("leveler", 60)],
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
    }
}

internal sealed record NoiseSample(Clip Audio, double Start, Bus Source);

// Every edit creates a new value. Previously queued instances keep their options and profile.
internal sealed record Stage(Filter Filter, bool Enabled = true, NoiseSample? Profile = null)
{
    private Dictionary<string, double> Values { get; init; } = [];
    public string Id => Filter.Id;
    public double this[string key] => Values.TryGetValue(key, out double v)
        ? v : Filter.Controls.Single(p => p.Key == key).Default;
    public bool Active => Enabled && (Filter.Normalizes || this["strength"] > 0);

    public Stage With(string key, double value)
    {
        var p = Filter.Controls.Single(field => field.Key == key);
        if (!double.IsFinite(value) || value < p.Min || value > p.Max || (p.Increment == 1 && value != Math.Round(value)))
            throw new ArgumentOutOfRangeException(nameof(value));
        return this with { Values = new(Values) { [key] = value } };
    }

    public string Summary(bool ru)
    {
        if (Filter.Normalizes)
            return $"{this["target"]:0.#} {Filter.Parameters[0].Unit}";
        string level = $"{this["strength"]:0}%";
        return Id switch
        {
            "dsp" => $"{this["hum_frequency"]:0.#} {(ru ? "Гц" : "Hz")} × {this["hum_harmonics"]}  ·  {level}",
            "spectral" when Profile != null => $"{(ru ? "Профиль" : "Profile")}  ·  {level}",
            _ => level
        };
    }

    public object Request()
    {
        if (Filter.Normalizes)
            return new { action = "normalize", mode = Id, target = this["target"] };
        if (Id == "dsp")
            return new
            {
                action = "denoise",
                method = Id,
                strength = this["strength"] / 100,
                hum_frequency = this["hum_frequency"],
                hum_harmonics = (int)this["hum_harmonics"],
                low_cut = this["low_cut"]
            };
        return new
        {
            action = "denoise",
            method = Id,
            strength = this["strength"] / 100,
            effect_options = Filter.Parameters.ToDictionary(p => p.Key, p => this[p.Key])
        };
    }
}
