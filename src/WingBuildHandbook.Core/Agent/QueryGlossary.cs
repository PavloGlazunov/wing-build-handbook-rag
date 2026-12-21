namespace WingBuildHandbook.Core.Agent;

/// <summary>
/// Ukrainian build-vocabulary → the English term the datasheets use ("уарт" → UART, "приймач" → receiver). Used when a search
/// arrives without an English wording: the English terms found in the Ukrainian text are appended to it, so the query still
/// carries the words the documents contain. Deterministic, no model call; matching is by word stem because Ukrainian inflects
/// ("приймача", "приймачу", "приймачі").
/// </summary>
public static class QueryGlossary
{
    /// <summary>Longest ending a word may have after a stem ("приймач" + "ами").</summary>
    private const int MaxEnding = 3;

    /// <summary>
    /// <c>Forms</c> are whole words, for short or ambiguous roots where a prefix would over-match: "пад" would also open "падіння",
    /// "виход" "виходить", "режим" "режисер". <c>Stems</c> are roots of at least 6 letters that take any ending up to three characters.
    /// </summary>
    private sealed record Entry(string English, string[] Forms, string[] Stems);

    private static readonly Entry[] Entries =
    [
        new("UART", ["уарт", "юарт", "уарти", "уарта", "уарту", "уартів", "уартах", "уартам"], []),
        new("pad", ["пад", "пади", "паду", "падів", "падах", "падам", "падами", "вивід", "виводи", "виводів"], ["контакт"]),
        new("pinout", [], ["розпіновк", "розпиновк"]),
        new("receiver", ["рх", "ерікс"], ["приймач", "ресивер", "рісивер"]),
        new("transmitter", ["тх", "теікс"], ["передавач"]),
        new("video transmitter VTX", [], ["відеопередавач", "відеопередатчик"]),
        new("VTX", ["втх"], []),
        new("flight controller FC", ["польотник", "пк"], ["польотн", "полетн", "контролер"]),
        new("ESC speed controller", [], ["регулятор"]),
        new("motor", ["мотор", "мотори", "мотора", "мотору", "моторів", "мотором", "моторах"], ["двигун"]),
        new("propeller", ["гвинт", "гвинта", "гвинти", "гвинту", "гвинтів", "гвинтом"], ["пропелер"]),
        new("battery cells", ["банок", "банки", "банку", "банка"], ["акумулятор", "батаре"]),
        new("power supply", [], ["живленн"]),
        new("voltage", [], ["напруг", "напруж"]),
        new("current", ["струм", "струму", "струмі", "струмом", "струми", "струмів", "ампер", "ампера", "амперів", "ампери"], []),
        new("GPS", ["гпс", "джіпіес"], []),
        new("compass magnetometer", [], ["компас", "магнітомет"]),
        new("barometer", [], ["барометр"]),
        new("antenna", ["антена", "антени", "антену", "антені", "антен", "антенах", "антеною"], []),
        new("servo", ["серво"], ["сервопривід", "сервомашинк", "сервоприв"]),
        new("solder", ["пайка", "пайки", "пайку", "пайці", "пайкою", "паяти", "спаяти"], ["припаяти", "паяльн"]),
        new("connect wiring", ["схема", "схеми", "схему", "схемі", "схемою"], ["проводк", "підключ", "під'єдн", "підєдн", "з'єднат", "з'єднан"]),
        new("firmware flash", [], ["прошивк", "прошити", "перепрошив"]),
        new("configuration setup", [], ["налаштуван", "налаштув", "конфігурац", "конфігуратор"]),
        new("mode", ["режим", "режими", "режиму", "режимі", "режимом", "режимів"], []),
        new("stall", [], ["звалюван", "звалюв"]),
        new("cruise", [], ["крейсерськ"]),
        new("speed", [], ["швидкіст", "швидкост"]),
        new("wingspan", [], ["розмах"]),
        new("wing", ["крило", "крила", "крилі", "крилу"], []),
        new("airplane", ["літак", "літака", "літаку", "літаком", "літаки", "літаків"], []),
        new("weight", ["вага", "ваги", "вазі", "вагу", "вагою", "маса", "масу"], []),
        new("range", [], ["дальніст", "дальност"]),
        new("frequency band", [], ["частот", "діапазон"]),
        new("power output", [], ["потужніст", "потужност"]),
        new("telemetry", [], ["телеметр"]),
        new("binding", [], ["біндинг", "забіндити", "прив'яз"]),
        new("LED", ["лед", "леди", "ледів", "ледом"], ["світлодіод", "індикатор"]),
        new("video", ["відео"], []),
        new("camera", ["камера", "камери", "камеру", "камері", "камерою"], []),
        new("timer", [], ["таймер"]),
        new("output", ["вихід", "виході", "виходи", "виходу", "виходів", "виходом", "виходах"], []),
        new("reset", ["резет", "резету", "резеті"], ["скидання", "перезавантаж"]),
        new("pitot airspeed sensor", ["трубка", "трубки", "трубку", "трубкою", "піто"], []),
    ];

    /// <summary>The English terms for the glossary words found in <paramref name="text"/>, in order of appearance and without repeats; empty when there are none.</summary>
    public static IReadOnlyList<string> Terms(string text)
    {
        List<string> found = [];
        foreach (var word in Words(text))
        {
            foreach (var entry in Entries)
            {
                if (!entry.Forms.Contains(word) && !entry.Stems.Any(stem => HasStem(word, stem))) continue;
                foreach (var term in entry.English.Split(' '))
                    if (!found.Contains(term, StringComparer.OrdinalIgnoreCase)) found.Add(term);
                break;
            }
        }
        return found;
    }

    /// <summary>The text with its English terms appended; the text itself when it has none, or is already English.</summary>
    public static string Expand(string text)
    {
        var terms = Terms(text);
        return terms.Count == 0 ? text : $"{text} ({string.Join(' ', terms)})";
    }

    private static bool HasStem(string word, string stem) =>
        word.Length - stem.Length <= MaxEnding && word.StartsWith(stem, StringComparison.Ordinal);

    /// <summary>Lowercase letter runs; the apostrophe stays inside a word ("з'єднати").</summary>
    private static IEnumerable<string> Words(string text)
    {
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var inWord = i < text.Length && (char.IsLetter(text[i]) || (start >= 0 && text[i] is '\'' or 'ʼ' or '’'));
            if (inWord && start < 0) start = i;
            else if (!inWord && start >= 0)
            {
                yield return text[start..i].ToLowerInvariant().Replace('ʼ', '\'').Replace('’', '\'');
                start = -1;
            }
        }
    }
}
