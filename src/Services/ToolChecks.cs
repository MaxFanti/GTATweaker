using GTAOptimazer.Panels;

namespace GTAOptimazer.Services;

// Синтетические ответы и категории. Тест не обращается к сети, службам Windows и файлам очистки.
internal static class ToolChecks
{
    public static string SelfTest()
    {
        var lines = new List<string>();
        void Check(string name, bool ok) => lines.Add((ok ? "OK    " : "FAIL  ") + name);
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
}
