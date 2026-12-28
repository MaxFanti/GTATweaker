using GTAOptimazer.Panels;

namespace GTAOptimazer.Services;

// Синтетические ответы и категории. Тест не обращается к сети, службам Windows и файлам очистки.
internal static class ToolChecks
{
    public static string SelfTest()
    {
        var lines = new List<string>();
        void Check(string name, bool ok) => lines.Add((ok ? "OK    " : "FAIL  ") + name);
        const string obs = @"D:\SteamLibrary\steamapps\common\OBS Studio\bin\64bit\obs64.exe";
        var previousGames = GameDetector.CustomList();
        try
        {
            GameDetector.SetCustom([new() { Name = "OBS Studio", Exe = obs }, new() { Name = "Игра", Exe = @"D:\Games\City\City.exe" }]);
            Check("OBS и его дочерние процессы исключаются из распознавания игр Steam, Epic и ручных записей",
                !GameDetector.LooksLikeGame(obs) && !GameDetector.LooksLikeGame(obs.Replace("obs64", "helper")) &&
                GameDetector.MatchCustom(@"D:\Games\City\OBS32.exe") == null &&
                GameDetector.Identify(@"D:\Epic Games\Tools\obs-browser-page.exe", "obs-browser-page", 1L << 30) == null &&
                GameDetector.Identify(null, "OBS64", 1L << 30) == null && GameDetector.CustomList().Count == 1);
            Check("OBS исключается из библиотеки, старого кэша и полноэкранного поиска",
                GameLibrary.IsRecordingApp(new() { Title = "OBS Studio", Source = "steam" }) &&
                GameFinder.NotGameFound(new() { Title = "Запись", Source = "behavior", Exe = obs }) != null &&
                GameFinder.NotGameReason(@"D:\Apps\oBs-Studio\bin\helper.exe") != null &&
                new PanelHost { Sessions = () => [new() { Game = "obs-studio" }, new() { Game = "Observation" }] }.GameNames().SequenceEqual(["Observation"]));
            Check("Распознаются GTA V, вручную добавленная игра и игры с OBS в начале названия",
                GameDetector.Identify(null, "GTA5", 1L << 30) == "Grand Theft Auto V" &&
                GameDetector.LooksLikeGame(@"D:\Games\City\City.exe") &&
                GameDetector.LooksLikeGame(@"D:\Steam\steamapps\common\Observation\Observation.exe") &&
                !GameLibrary.IsRecordingApp(new() { Title = "Obscure" }));
        }
        finally { GameDetector.SetCustom(previousGames); }
        Check("Блокировка графики указывает конкретную игру и пропускает OBS",
            MainWindow.RunningGta([new(1, "obs64", 0)]) == null &&
            MainWindow.RunningGta([new(2, "GTA5_BE", 0)]) == "GTA V" &&
            MainWindow.RunningGta([new(3, "FiveM_b3095_GTAProcess", 0)]) == "FiveM" &&
            MainWindow.RunningGta([new(4, "GTA5_Enhanced", 0)]) == "GTA V Enhanced");
        CheckPower(Check);
        var router = new PingTarget();
        var internet = new PingTarget();
        NetworkAssessment Assess() => NetworkAssessment.Evaluate(internet.Stats(), router.Stats());
        Check("Нет выводов о сети до замеров", Assess().Kind == PkKind.Accent && Assess().Router == RouteLevel.Wait);
        for (int n = 0; n < 60; n++)
        {
            router.Add(2);
            internet.Add(n == 59 ? double.NaN : 21);
        }
        var once = Assess();
        Check("Один пропуск из 60 виден и в тексте, и на схеме", once.Kind == PkKind.Warn &&
            once.Detail.Contains($"{100d / 60:0.0} %") && once.InternetHint.Contains("потери") && once.Router == RouteLevel.Ok);
        internet.Add(double.NaN);
        router.Reset();
        Check("При неизвестном роутере нет локализации сбоя", Assess().Router == RouteLevel.Wait && Assess().Detail.Contains("определить нельзя"));
        for (int n = 0; n < 10; n++) router.Add(double.NaN);
        var silent = Assess();
        Check("Роутер не отвечает, нельзя обвинять провайдера", silent.Detail.Contains("не отвечает") && silent.Detail.Contains("определить нельзя")
            && silent.Router == RouteLevel.Wait && silent.Internet == RouteLevel.Bad && !silent.Detail.Contains("провайдер"));
        internet.Reset();
        for (int n = 0; n < 6; n++) internet.Add(double.NaN);
        internet.Add(30);
        Check("Один ответ не даёт ложного разброса", !Assess().Detail.Contains("NaN") && !Assess().InternetHint.Contains("NaN"));
        internet.Reset();
        router.Reset();
        for (int n = 0; n < 10; n++) { router.Add(1); internet.Add(24); }
        Check("Ровная связь без потерь", Assess().Kind == PkKind.Good);
        router.Add(double.NaN);
        Check("Обнаружена потеря на участке до роутера", Assess().Router == RouteLevel.Bad && Assess().Title.Contains("роутером"));
        using (var monitor = new NetMonitor())
        {
            monitor.Internet.Add(220);
            monitor.Router.Add(44);
            monitor.Active = true; // Фоновый цикл Start не запускается.
            Check("Новый замер не показывает данные прежнего подключения",
                monitor.Internet.Stats().Count == 0 && monitor.Router.Stats().Count == 0);
        }

        Check("Заголовок диагностики обновляется при появлении и снятии замечаний", MainWindow.DiagnosticHeading(0, 0) == "Всё в порядке"
            && MainWindow.DiagnosticHeading(0, 1) == "Есть замечания" && MainWindow.DiagnosticHeading(1, 2).Contains("серьёзные"));
        CheckDiskSpace(Check);
        Check("Ни одна категория удаления не выбрана заранее", Cleaner.BuildItems().All(i => !i.Selected));
        Check("Автоочистка требует явного выбора", Cleaner.WeeklyItems(new AppSettings()).Count == 0);
        static CleanupResult Run(Func<long> clean) => CleanupResult.Run(new CleanItem { Title = "Кэш", Bytes = 100, Clean = clean });
        var denied = Run(() => throw new CleanupSkippedException("Закройте игру"));
        var error = Run(() => throw new IOException("Нет доступа"));
        var partial = Run(() => 64);
        var done = Run(() => 100);
        Check("Отказ очистки кэша сохраняет причину", !denied.Complete && denied.Message.Contains("Закройте игру") && denied.Bytes == 0);
        Check("Ошибка удаления попадает в отчёт", !error.Complete && error.Message.Contains("Нет доступа"));
        Check("При отсутствии удалений нет сообщения об успехе", !Run(() => 0).Complete &&
            CleanupResult.Heading([denied, error]) == "Нет подтверждённых удалений");
        Check("Частичное удаление не выдаётся за полное", partial.Bytes == 64 && !partial.Complete &&
            CleanupResult.Heading([denied, done]) == "Часть файлов удалена" && CleanupResult.Heading([done]) == "Очистка завершена");
        Check("Уменьшение свободного места и неизвестный размер показываются отдельно",
            CleanupResult.SpaceChange("C", 200, 100).Contains("уменьшилось") && CleanupResult.SpaceChange("C", null, 300).Contains("Не удалось"));
        return string.Join(Environment.NewLine, lines);
    }

    private static void CheckDiskSpace(Action<string, bool> check)
    {
        const long GiB = 1L << 30;
        static DiagFinding Finding(long free, long total) =>
            Diagnostics.DiskSpaceFinding("C:", free * GiB, total * GiB, isSystem: true, metrics: null);
        static int Score(DiagFinding finding) =>
            HealthScore.Compute(finding == null ? [] : [finding], [], DateTime.Now).Score;

        var ample = Finding(150, 1000);
        check("150 ГБ на системном диске не вызывают предупреждения и не снижают оценку здоровья",
            ample == null && Score(ample) == 100 && Finding(150, 2048) == null &&
            new ScanVolume { Free = 150 * GiB, Total = 2048 * GiB, IsSystem = true }.SpaceLevel == Severity.Ok);
        var low = Finding(20, 512);
        check("При малом запасе сохраняются предупреждение, ссылка на очистку и штраф",
            low is { Level: Severity.Warn, Link: "tab:Очистка" } && Score(low) == 100 - HealthScore.WarnPoints);
        var critical = Finding(8, 64);
        check("Меньше 10 ГБ на системном томе критично даже при остатке больше 10 %",
            critical?.Level == Severity.Bad && Score(critical) == 100 - HealthScore.BadPoints);
        check("Границы по объёму и проценту учитываются вместе",
            Finding(50, 1024) == null && Finding(49, 1024)?.Level == Severity.Warn &&
            Finding(19, 512)?.Level == Severity.Bad && Finding(10, 100)?.Level == Severity.Warn && Finding(10, 50) == null);
        check("Неизвестный объём и небольшой свободный том данных не дают ложной тревоги",
            Finding(0, 0) == null && DiskSpace.Level(5 * GiB, 8 * GiB, isSystem: false) == Severity.Ok);
    }

    private static void CheckPower(Action<string, bool> check)
    {
        string game = "Forza Horizon 5";
        GameNotice notice = null;
        var host = new PanelHost { Admin = true, DetectedGame = () => game, ShowGameNotice = n => notice = n };
        var s = host.Settings;
        s.Set("power.mode", PowerAuto.ModeAlways);
        s.KnownApplied.Add(Tweaks.PowerTitle);
        var active = new PowerScheme { Guid = Guid.NewGuid().ToString(), Name = "Пример", Active = true, IsMax = true };
        var chosen = new PowerScheme { Guid = Guid.NewGuid().ToString(), Name = "Пример" };
        bool success = true, cleared = false;
        string applied = null;
        (bool Ok, string Message) Pick(string guid) => PowerAuto.SelectScheme(host, guid, [active, chosen],
            id => { applied = id; return success; }, () => cleared = true);
        check("Игра блокирует смену схемы до записи в Windows",
            !Pick(chosen.Guid).Ok && notice?.Game == game && notice.Reason.Contains("Схема") && applied == null);
        game = null;
        check("Несуществующий GUID и повторный выбор активной схемы ничего не меняют",
            !Pick("нет").Ok && !Pick(Guid.NewGuid().ToString()).Ok && Pick(active.Guid).Ok && applied == null && !cleared);
        success = false;
        check("При отказе Windows режим «Всегда» сохраняется", !Pick(chosen.Guid).Ok &&
            PowerAuto.ModeOf(s) == PowerAuto.ModeAlways && s.KnownApplied.Contains(Tweaks.PowerTitle) && !cleared);
        success = true;
        check("При совпадении имён выбирается нужный GUID, ручной выбор отменяет «Всегда»",
            Pick(chosen.Guid).Ok && applied == chosen.Guid && PowerAuto.ModeOf(s) == PowerAuto.ModeOff &&
            !s.KnownApplied.Contains(Tweaks.PowerTitle) && cleared);
        s.Set("power.mode", PowerAuto.ModeGame);
        s.Set("power.before", active.Guid);
        s.Set("power.gameset", active.Guid);
        check("Режим «Только в игре» сохраняется без устаревшей схемы отката", Pick(chosen.Guid).Ok &&
            s.Get("power.before") == "" && s.Get("power.gameset") == "" && PowerAuto.ModeOf(s) == PowerAuto.ModeGame);
    }
}
