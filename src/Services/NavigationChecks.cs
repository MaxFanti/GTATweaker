using System.Text;

namespace GTAOptimazer.Services;

/// <summary>Проверяет доступность переходов без запуска служб и применения настроек.</summary>
internal static class NavigationChecks
{
    public static string SelfTest()
    {
        var report = new StringBuilder();
        void Check(string name, bool ok) => report.AppendLine((ok ? "OK    " : "FAIL  ") + name);

        var pages = SystemSections.Build(() => null, () => { });
        bool Opens(string target) => MainWindow.CanOpenPage(target, pages);
        Check("Разделы имеют уникальные имена", pages.Select(p => p.Title).Distinct().Count() == pages.Count);
        Check("У всех разделов есть значки и обработчики", pages.All(p =>
            p.Icon != null && p.Group.Icon != null && p.Create != null && !string.IsNullOrWhiteSpace(p.Label)));
        Check("Все пункты каталога открываются напрямую", pages.All(p => Opens("sys:" + p.Title)));
        Check("Поиск по названию, группе и описанию независимо от регистра",
            pages.SingleOrDefault(p => p.Matches(["ОЗУ", "игр", "памя"]))?.Title == "Память в игре");
        Check("Основные вкладки окна", new[] { "Обзор", "Графика", "Фризы и FPS", "Мониторинг", "Система", "Соцсети" }
            .All(t => Opens("tab:" + t)));
        Check("Вкладки из разбора фризов", GtaLag.Guides.All(g => Opens("tab:" + g.Target)));
        Check("Вкладки диагностики", new[] { "Мониторинг", "Диагностика", "Оптимизация", "Очистка", "Сеть" }
            .All(t => Opens("tab:" + t)));
        Check("Ссылки на системные настройки", new[] { "Автозагрузка", "Драйверы", "Питание", "Вентиляторы", "Память в игре", "Монитор",
            "Сбои драйвера", "Файл подкачки", GpuVendors.SectionTitle(GpuVendors.MainVendor) }.All(t => Opens("sys:" + t)));

        var settings = new AppSettings();
        settings.SetBool("module." + Modules.Fans, false);
        var visible = pages.Where(p => !Modules.SectionHidden(settings, p.Title)).ToList();
        Check("Скрытый модуль не даёт ссылку", !MainWindow.CanOpenPage("sys:Вентиляторы", visible)
            && MainWindow.CanOpenPage("sys:Монитор", visible));
        Check("Отброшены пустые, устаревшие и посторонние ссылки", new[] { null, "", "tab:", "sys:", "sys:Нет раздела",
            "tab:Нет вкладки", "file:Монитор" }.All(t => !Opens(t)));
        return report.ToString();
    }
}
