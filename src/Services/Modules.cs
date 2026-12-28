using System.Text;

namespace GTAOptimazer.Services;

/// <summary>
/// Модули программы, которые можно выключить (идея из отзыва HotFox 87, 25.11.2026): выключенный не запускает свою службу
/// и не показывает свой раздел. Применяется при запуске программы — после переключения программа перезапускается.
/// «Обзор», «Диагностика», «Оптимизация» и прочие разделы без фоновой работы не выключаются.
/// </summary>
public static class Modules
{
    public sealed record Module(string Id, string Title, string What, string When, string[] Sections, string[] Services, bool Default = true);

    public const string Battery = "battery", Memory = "memory", Scenarios = "scenarios",
        Power = "power", Updates = "updates", Lighting = "lighting", Phone = "phone", AppTime = "apptime", Fans = "fans";

    public static readonly Module[] All =
    {
        new(Battery, "Заряд устройств", "Мыши, гарнитуры, геймпады, клавиатуры", "всегда, в фоне", new[] { "Заряд устройств" }, new[] { "DeviceBattery" }),
        new(Memory, "Память в игре", "Подсказка при нехватке памяти, «Освободить память»", "при запуске игры", new[] { "Память в игре" }, new[] { "MemoryBoost" }),
        new(Scenarios, "Сценарии при запуске игры", "Второй монитор, частота, экран", "при запуске и выходе из игры", new[] { "Сценарии" }, new[] { "GameScenario" }),
        new(Power, "Электричество", "Сколько потребляет компьютер и во что это обходится", "всегда, в фоне", new[] { "Электричество" }, new[] { "PowerCost" }),
        new(Updates, "Обновления Windows", "Пауза загрузки обновлений, пока идёт игра", "при запуске игры", new[] { "Обновления Windows" }, new[] { "UpdateGuard" }),
        new(Lighting, "Подсветка", "Цвет и эффекты платы, мыши, гарнитуры", "при запуске программы", new[] { "Подсветка" }, new[] { "Lighting" }),
        new(Phone, "Телефон", "Панель и пульт на телефоне, OBS", "пока включён в своём разделе", new[] { "Телефон" }, new[] { "PhoneServer", "Remote" }),
        new(AppTime, "Время в программах", "Сколько времени в какой программе", "всегда, раз в 5 секунд", new[] { "Время в программах" }, Array.Empty<string>(), Default: false),
        new(Fans, "Вентиляторы видеокарты", "Своя кривая оборотов", "всегда, если задана кривая", new[] { "Вентиляторы" }, new[] { "FanControl" }),
    };

    private static string Key(string id) => "module." + id;

    /// <summary>Включён ли модуль.</summary>
    public static bool On(AppSettings s, string id)
    {
        if (s == null) return true;
        var m = All.FirstOrDefault(x => x.Id == id);
        return s.GetBool(Key(id), m?.Default ?? true);
    }


    /// <summary>Модуль переключили (раздел «Модули программы»): окно сразу показывает или прячет разделы модулей,
    /// которые включаются без перезапуска («Время в программах»).</summary>
    public static event Action<string> Changed;

    public static void Set(AppSettings s, string id, bool on)
    {
        s.SetBool(Key(id), on);
        s.Save();
        Changed?.Invoke(id);
    }

    /// <summary>Раздел «Системы» скрыт, потому что его модуль выключен.</summary>
    public static bool SectionHidden(AppSettings s, string title) => All.Any(m => m.Sections.Contains(title) && !On(s, m.Id));

    /// <summary>Службу не запускать: её модуль выключен.</summary>
    public static bool ServiceSkipped(AppSettings s, string service) => All.Any(m => m.Services.Contains(service) && !On(s, m.Id));

    public static string SelfTest()
    {
        var sb = new StringBuilder();
        var fails = new List<string>();
        void Check(string what, bool ok) { sb.AppendLine((ok ? "  ok  " : "  FAIL ") + what); if (!ok) fails.Add(what); }
        var s = new AppSettings();
        Check("по умолчанию всё включено, кроме «Времени в программах»", All.All(m => On(s, m.Id) == m.Default) && !On(s, AppTime));
        Set(s, Lighting, false);
        Check("подсветка выключена — раздел скрыт и служба не запускается", SectionHidden(s, "Подсветка") && ServiceSkipped(s, "Lighting") && !SectionHidden(s, "Монитор"));
        Check("у каждого модуля своё имя", All.Select(m => m.Id).Distinct().Count() == All.Length);
        return (fails.Count == 0 ? "OK" : "FAIL: " + string.Join("; ", fails)) + Environment.NewLine + sb;
    }
}
