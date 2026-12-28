using System.Windows;
using System.Windows.Controls;
using GTAOptimazer.Services;

namespace GTAOptimazer;

/// <summary>Обслуживание системы: переход к отдельному пункту очистки и плановая очистка.</summary>
public partial class MainWindow
{
    private void InitUpkeep()
    {
        // Плановая очистка — только по явному согласию (ключ clean.weekly.optin); прежнее «включено по умолчанию» не считается.
        AutoCleanCheck.IsChecked = Cleaner.WeeklyOptedIn(settings);
        AutoCleanCheck.IsEnabled = admin;
        // Оттенки рамок карточек (смесь двух кистей темы): отмеченная категория и запись автозагрузки.
        PageClean.Resources["CleanOnEdge"] = GTAOptimazer.Panels.CInk.Mix("Line", "Accent", 0.45);
        StartupBody.Resources["StartupOnEdge"] = GTAOptimazer.Panels.CInk.Mix("Line", "Ink1", 0.3);
        UpdateAutoCleanText();
        UpdateCleanSelection();
    }

    // ================================================================== ссылка на пункт очистки
    /// <summary>Открыть «Очистку», где отмечен только этот пункт (ссылка из раздела «Сбои драйвера» для кэша шейдеров).</summary>
    private void OpenCleanFor(string title)
    {
        SelectTab(PgClean);
        if (cleanDrive != Cleaner.SystemDrive) SwitchCleanDrive(Cleaner.SystemDrive);
        var item = cleanAll.FirstOrDefault(i => i.Title == title);
        if (item == null) return;
        // Пришли за одним пунктом — остальные (корзина, кэш обновлений) не должны удалиться заодно.
        foreach (var i in cleanAll) i.Selected = i == item;
        if (!scanned && BtnScan.IsEnabled) BtnScan_Click(BtnScan, new RoutedEventArgs());
        else Motion.SetText(CleanSummary, L.F("Отмечен только пункт «{0}». Проверьте размер и нажмите «Очистить».", L.T(title)));
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (CleanList.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement row) row.BringIntoView();
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ================================================================== плановая очистка
    private void AutoCleanCheck_Click(object sender, RoutedEventArgs e)
    {
        Cleaner.SetWeeklyOptIn(settings, AutoCleanCheck.IsChecked == true);
        settings.AutoCleanWeekly = AutoCleanCheck.IsChecked == true;
        settings.Save();
        UpdateAutoCleanText();
        // Пометка «раз в неделю» у карточек — только пока плановая очистка включена.
        var weekly = Cleaner.WeeklyItems(settings).Select(i => i.Title).ToHashSet();
        foreach (var i in cleanAll) i.Weekly = weekly.Contains(i.Title);
        CleanList.Items.Refresh();
    }

    private void UpdateAutoCleanText()
    {
        AutoCleanLast.Text = !admin ? L.T("Работает только с правами администратора.")
            : settings.LastAutoClean == DateTime.MinValue ? (Cleaner.WeeklyOptedIn(settings) ? L.T("Первая плановая очистка — через несколько минут после запуска.") : "")
            : Cleaner.WeeklyOptedIn(settings)
                ? L.F("Последняя плановая очистка — {0:d MMMM}, следующая — около {1:d MMMM}.", settings.LastAutoClean, settings.LastAutoClean.AddDays(7))
                : L.F("Последняя плановая очистка — {0:d MMMM}.", settings.LastAutoClean);
    }

    private bool autoCleaning;

    /// <summary>Раз в неделю — безопасные категории, только с правами администратора и не во время игры.</summary>
    private void CheckWeeklyClean()
    {
        if (!Cleaner.WeeklyOptedIn(settings) || !admin || autoCleaning || busy > 0 || recorder.IsRecording || detectedGame != null) return;
        if ((DateTime.Now - settings.LastAutoClean).TotalDays < 7) return;
        autoCleaning = true;
        Task.Run(() =>
        {
            long freed = 0;
            foreach (var item in Cleaner.WeeklyItems(settings))
            {
                try { freed += item.Clean(); } catch (Exception ex) { Log.Error("плановая очистка: " + item.Title, ex); }
            }
            OnUi(() =>
            {
                autoCleaning = false;
                settings.LastAutoClean = DateTime.Now;
                settings.Save();
                UpdateAutoCleanText();
                UpdateDrives();
                if (settings.AlertsEnabled && freed >= 50L * 1024 * 1024)
                    tray.Notify(L.T("Плановая очистка"), L.F("Удалены временные файлы и старые журналы: освобождено {0}.", Fmt.Size(freed)));
            });
        });
    }
}
