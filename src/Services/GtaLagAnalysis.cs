namespace GTAOptimazer.Services;

internal sealed record LagGuide(string Title, string Advice, string Target, string Source, string Url);
internal sealed record LagFinding(LagGuide Guide, string Evidence, string Confidence, int Overlaps);

internal sealed partial class GtaLag
{
    private const string Nvidia = "https://www.nvidia.com/en-us/geforce/news/grand-theft-auto-v-pc-graphics-and-performance-guide/";
    private const string Windows = "https://support.microsoft.com/ru-ru/windows/experience/performance-optimization/tips-to-improve-pc-performance-in-windows";
    private const string Network = "https://support.rockstargames.com/articles/52C2oBx4yUOClVNK6enH8z/grand-theft-auto-online-pc-connection-troubleshooting";
    private const string Rockstar = "https://support.rockstargames.com/articles/1yIMMXYwArdpjqwe6RDItY/gtav-pc-general-troubleshooting-installation-issues-crashes-freezes-poor-performance";
    private const string Verify = "https://support.rockstargames.com/articles/1LPrvXoriD2629aSKW2gnQ/how-to-verify-game-files-in-the-rockstar-games-launcher";
    private const string Graphics = "Графика GTA V";
    private static readonly LagGuide Gpu = new("Высокая нагрузка на GPU",
        "Если FPS ниже желаемого, отключите MSAA и повторите маршрут. За городом отдельно проверьте качество травы. При стабильном FPS высокая загрузка GPU нормальна.", Graphics, "NVIDIA", Nvidia);
    private static readonly LagGuide Vram = new("Мало свободной видеопамяти",
        "Уменьшите качество текстур на одну ступень. Перезапустите игру и сравните тот же участок. Показатель включает другие приложения и сам по себе не доказывает нехватку памяти.", Graphics, "NVIDIA", Nvidia);
    private static readonly LagGuide Ram = new("Мало доступной оперативной памяти",
        "В диспетчере задач отсортируйте процессы по памяти. Сохраните работу, закройте ненужные вкладки и приложения и повторите поездку.", "Оптимизация", "Microsoft", Windows);
    private static readonly LagGuide Cpu = new("Загружен отдельный поток CPU",
        "Сравните пустую улицу и людное место. Проверьте фоновые задачи и попробуйте уменьшить расширенную дальность прорисовки. Счётчик учитывает всю систему.", Graphics, "NVIDIA", Nvidia);
    private static readonly LagGuide Heat = new("Драйвер сообщает о тепловом ограничении GPU",
        "Проверьте, свободны ли вентиляционные отверстия и работают ли вентиляторы. Сравните температуру и плавность после охлаждения при той же нагрузке.", "Мониторинг", "AMD", "https://www.amd.com/en/resources/support-articles/faqs/TS-Tips.html");
    private static readonly LagGuide Drive = new("Подгрузка данных при занятом диске",
        "Приостановите загрузки и проверьте столбец «Диск» в диспетчере задач. Повторите поездку. Активность диска и операции игры могут относиться к разным файлам.", "Мониторинг", "Microsoft", Windows);
    private static readonly LagGuide Tasks = new("Фоновая нагрузка на CPU",
        "В диспетчере задач проверьте столбец «ЦП». Приостановите ненужную запись или другую тяжёлую задачу и повторите тест. Оставьте системные службы включёнными.", "Оптимизация", "Microsoft", Windows);
    private static readonly LagGuide Net = new("Задержка до игрового узла",
        "Если игроки перемещаются рывками при ровной картинке, сравните Wi-Fi и кабель. Проверьте статус GTA Online или своего RP-проекта. Пинг не показывает, где именно возникла задержка.", "Сеть", "Rockstar", Network);
    private static readonly LagGuide Frames = new("Скачки времени кадра",
        "Повторите маршрут без меню и загрузочных экранов. Проверьте обновления GTA V и видеодрайвера. Меняйте по одному параметру и сравнивайте пики.", "Диагностика", "Rockstar", Rockstar);

    // Symptom guides remain available without telemetry. Links are fixed in the app, never read from reports.
    public static readonly LagGuide[] Guides =
    [
        Gpu with { Title = "Просадки за городом и в траве" },
        Cpu with { Title = "Низкий FPS в центре города" },
        Vram with { Title = "Исчезают текстуры на RP-сервере", Advice = "Проверьте то же место в сюжетном режиме и на другом сервере. Если проблема только на одном проекте, передайте поддержке место и время. " + Vram.Advice },
        Drive with { Title = "Рывки при быстрой езде" },
        Net with { Title = "Машины телепортируются, FPS ровный" },
        Heat with { Title = "Сначала плавно, через полчаса хуже" },
        Frames with { Title = "Игра замирает при хорошем FPS" },
        new("Вылеты или повреждённые файлы",
            "Сохраните копии модификаций. В Rockstar Games Launcher откройте «Настройки», выберите GTA V и запустите проверку целостности. Для Steam или Epic используйте проверку в своей библиотеке. Изменённые файлы могут быть заменены.", "Диагностика", "Rockstar", Verify),
        new("Majestic RP не подключается",
            "Проверьте соединение и доступность проекта. Если другие серверы работают, запишите точный текст ошибки и время и передайте их в поддержку Majestic. Не отключайте защиту Windows.", "Сеть", "Majestic Wiki", "https://wiki.majestic-rp.ru/ru/posts/problemy-i-resheniya"),
        Ram, Tasks
    ];

    internal static double Median(IEnumerable<double> values)
    {
        var sorted = values.Where(double.IsFinite).Order().ToArray();
        int n = sorted.Length;
        return n == 0 ? double.NaN : (sorted[(n - 1) / 2] + sorted[n / 2]) / 2;
    }

    // Confidence applies to a repeated association, not to causality. Network and frame timing are separate.
    internal static LagFinding[] Analyze(LagPoint[] data)
    {
        if (data.Length < 8) return [];
        var result = new List<LagFinding>();
        int spikes = data.Count(p => p.Spike);
        void Rule(LagGuide guide, Func<LagPoint, bool> observed, Func<LagPoint, bool> condition, Func<LagPoint[], string> evidence)
        {
            var measured = data.Where(observed).ToArray();
            var hits = measured.Where(condition).ToArray();
            int both = hits.Count(p => p.Spike);
            if (hits.Length < 2 || (both < 2 && hits.Length < Math.Max(3, measured.Length * .2))) return;
            // Пропуски датчика не означают, что в эти моменты нагрузка была низкой.
            int withPeak = measured.Count(p => p.Spike);
            int steady = measured.Count(p => p.Fps > 0 && !p.Spike);
            bool associated = both >= 3 && both >= withPeak * .5 && withPeak >= spikes * .5 && steady >= 5
                && both / (double)withPeak > hits.Count(p => p.Fps > 0 && !p.Spike) / (double)steady + .25;
            string detail = $"{evidence(hits)} · {hits.Length} из {measured.Length} замеров с показаниями.";
            if (withPeak > 0) detail += $" Совпало с пиками в {both} из {withPeak} случаев.";
            if (both >= 2 && steady < 5) detail += " Для сравнения мало замеров без пиков.";
            result.Add(new(guide, detail, associated ? "Вероятная связь" : "Стоит проверить", both));
        }
        static bool Percent(double value) => value is >= 0 and <= 100;
        double highestTemp = data.Where(p => p.Temp is > 0 and < 150).Select(p => p.Temp).DefaultIfEmpty().Max();
        Rule(Heat, p => p.Temp is > 0 and < 150, p => p.Thermal && SessionAnalysis.TempConfirmed(p.Temp, highestTemp, false),
            a => $"До {a.Max(p => p.Temp):0} °C, сигнал драйвера");
        Rule(Ram, p => double.IsFinite(p.Free) && p.Free >= 0, p => p.Free < 1.5, a =>
        {
            string top = a.LastOrDefault(p => !string.IsNullOrEmpty(p.MemoryUsers))?.MemoryUsers;
            return $"Доступно от {a.Min(p => p.Free):0.0} ГБ" + (top == null ? "" : $". Больше всего памяти помимо игры занимали {top}");
        });
        Rule(Vram, p => Percent(p.Vram), p => p.Vram >= 94, a => $"Занято до {a.Max(p => p.Vram):0}% VRAM");
        Rule(Drive, p => Percent(p.Disk) && double.IsFinite(p.Io) && p.Io >= 0,
            p => p.Disk >= 90 && p.Io >= 10, a => $"Диск до {a.Max(p => p.Disk):0}%, ввод-вывод игры до {a.Max(p => p.Io):0} МБ/с");
        Rule(Tasks, p => Percent(p.BackgroundCpu), p => p.BackgroundCpu >= 15, a =>
        {
            var top = a.MaxBy(p => p.BackgroundCpu);
            return $"{top.Background ?? "Фоновый процесс"} · до {top.BackgroundCpu:0}% CPU";
        });
        Rule(Cpu, p => Percent(p.Core) && Percent(p.Gpu), p => p.Core >= 94 && p.Gpu < 85, a => $"Поток до {a.Max(p => p.Core):0}%, GPU ниже 85%");
        Rule(Gpu, p => Percent(p.Gpu), p => p.Gpu >= 96, a => $"GPU до {a.Max(p => p.Gpu):0}%");
        var pings = data.Select(p => p.Ping).Where(v => double.IsFinite(v) && v > 0).ToArray();
        double median = Median(pings);
        if (pings.Length >= 6 && (median >= 120 || pings.Count(v => v >= median + 60) >= 2))
            result.Add(new(Net, $"Медиана {median:0} мс, максимум {pings.Max():0} мс. Сетевой лаг и задержка кадра измеряются отдельно.", "Стоит проверить", 0));
        if (spikes > 0 && !result.Any(r => r.Overlaps >= 2))
            result.Insert(0, new(Frames, "Устойчивого совпадения с нагрузкой не видно. Среди пиков могут быть загрузки игры.", "Причина неясна", 0));
        return result.OrderByDescending(r => r.Confidence == "Вероятная связь").ThenByDescending(r => r.Overlaps).ToArray();
    }
}
