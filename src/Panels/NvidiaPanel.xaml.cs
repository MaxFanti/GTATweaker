using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GTAOptimazer.Services;

namespace GTAOptimazer.Panels;

/// <summary>Раздел «Настройки NVIDIA по играм»: общие настройки драйвера и профили установленных игр.</summary>
public partial class NvidiaPanel : UserControl, ISystemPanel
{
    private PanelHost host;
    private NvTarget current;
    private int generation;     // номер загрузки: результат устаревшей загрузки отбрасывается
    private bool busy;

    private readonly StickyBar sticky;

    public NvidiaPanel()
    {
        InitializeComponent();
        SysLook.FitWidth(this, Root, 1200);
        sticky = new StickyBar(this, Bar);
        SizeChanged += (_, _) => Layout();
    }

    private void Layout()
    {
        int columns = ActualWidth >= 1080 ? 4 : ActualWidth >= 820 ? 3 : ActualWidth >= 540 ? 2 : 1;
        TargetList.Tag = Math.Clamp(TargetList.Items.Count, 1, columns);
        SysLook.DockNotes(BarNotes, ActualWidth >= 760);
        sticky.Later();
    }

    public void Attach(PanelHost h)
    {
        host = h;
        AdminNote.Visibility = host.Admin ? Visibility.Collapsed : Visibility.Visible;
        Rows.IsEnabled = host.Admin;        // без прав администратора — только просмотр
    }

    public void Shown() => Reload(current?.Title, null);

    /// <summary>Перечитать профили в фоне; keep — какой профиль оставить выбранным, result — итог только что сделанного действия.</summary>
    private void Reload(string keep, string result)
    {
        if (host == null) return;
        int gen = ++generation;
        var sessions = host.Sessions();
        Task.Run(() =>
        {
            NvState state;
            try { state = Fake() ?? NvidiaProfiles.Scan(sessions); }
            catch (Exception ex) { state = new NvState { Reason = L.F("Не удалось прочитать профили драйвера: {0}", ex.Message) }; }
            host.Ui(() =>
            {
                if (gen != generation) return;
                Show(state, keep);
                if (result != null) Result.Text = result;
            });
        });
    }

    /// <summary>
    /// Для снимков раздела при проверке на чужом железе: GTAOPTIMAZER_FAKE_GPU=«AMD|AMD Radeon RX 7800 XT|0» (производитель|название|встроенная 0/1|батарея 0/1).
    /// Без переменной — null, раздел читает настоящий драйвер.
    /// </summary>
    private static NvState Fake()
    {
        var parts = (Environment.GetEnvironmentVariable("GTAOPTIMAZER_FAKE_GPU") ?? "").Split('|');
        if (parts.Length < 2) return null;
        var st = new NvState();
        string vendor = parts[0];
        NvidiaProfiles.Advise(st, vendor, parts[1], parts.Length > 2 && parts[2] == "1", false, "", GameTuning.FrameCap(), GameTuning.Refresh(),
            GpuVendors.FindControlApp(vendor) is string app && app != "" ? app : vendor is "AMD" or "Intel" ? "demo" : "", parts.Length > 3 && parts[3] == "1");
        return st;
    }

    internal void Show(NvState state, string keep)
    {
        Intro.Text = state.Vendor is "" or "NVIDIA"
            ? L.T("Выберите общий профиль NVIDIA или конкретную игру. Изменения сохраняются в драйвере, файлы игр остаются без изменений.")
            : GpuVendors.ControlApp(state.Vendor) is string app && app != ""
                ? L.F("Задержку и лимит FPS для видеокарт {0} меняют в приложении {1}. Программа в драйвер не пишет — только подсказывает, что и где поставить.", state.Vendor, app)
                : L.T("Программа в драйвер этой видеокарты не пишет — только подсказывает, что поставить в самих играх.");
        if (!state.Available)
        {
            State.Text = state.ReasonText;
            AdviceRows.ItemsSource = state.Advice;
            Fallback.Visibility = state.Advice.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            WorkBox.Visibility = Visibility.Collapsed;
            Pill.Visibility = Visibility.Collapsed;
            return;
        }
        Fallback.Visibility = Visibility.Collapsed;
        WorkBox.Visibility = Visibility.Visible;

        bool common = state.Targets.Any(t => t.Global && t.Changes > 0);
        int games = state.Targets.Count(t => !t.Global && t.Changes > 0);
        // «для 1 игры», «для 5 игр»: родительный падеж — слова «игры»/«игр» в словаре заняты под именительный, поэтому по-английски — здесь же.
        string forGames = L.Pick(games + " " + (games % 10 == 1 && games % 100 != 11 ? "игры" : "игр"), games == 1 ? "1 game" : games + " games");
        State.Text = !common && games == 0 ? L.T("Профили драйвера настроены")
            : games == 0 ? L.T("Проверьте общий профиль NVIDIA")
            : common ? L.F("Проверьте общий профиль и настройки {0}", forGames)
            : L.F("Проверьте настройки {0}", forGames);
        // Пилюля: сколько всего рекомендаций и применялось ли уже что-нибудь.
        int total = state.Targets.Sum(t => t.Changes);
        Pill.Kind = total == 0 ? PkKind.Good : PkKind.Accent;
        Pill.Text = total == 0 ? L.T("всё в порядке")
            : Fmt.Plural(total, "рекомендация", "рекомендации", "рекомендаций") + (state.Targets.Any(t => t.HasBackup) ? "" : " · " + L.T("ничего не применено"));
        Pill.Visibility = Visibility.Visible;
        ListHead.Note = state.Targets.Count.ToString();

        TargetList.ItemsSource = state.Targets;
        Layout();
        var pick = state.Targets.FirstOrDefault(t => t.Title == keep);
        // Для снимков раздела при проверке: номер профиля в списке можно задать снаружи.
        if (pick == null && int.TryParse(Environment.GetEnvironmentVariable("GTAOPTIMAZER_PANEL_SELECT"), out int index) && index >= 0 && index < state.Targets.Count)
            pick = state.Targets[index];
        TargetList.SelectedItem = pick ?? state.Targets.FirstOrDefault();
    }

    private void TargetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (current != null) foreach (var r in current.Rows) r.PropertyChanged -= Row_Changed;
        current = TargetList.SelectedItem as NvTarget;
        Result.Text = "";
        if (current == null) return;
        foreach (var r in current.Rows) r.PropertyChanged += Row_Changed;

        TargetTitle.Text = current.TitleText;
        TargetCaption.Text = current.Global ? L.T("Действуют на все игры и программы, у которых нет своего значения в профиле.")
            : current.Exe == "" ? L.T("Запускаемый файл игры не найден.")
            : current.HasProfile ? L.F("Профиль драйвера «{0}» · файл {1}", current.ProfileName, current.Exe)
            : L.F("Файл {0} · своего профиля нет, действуют общие настройки", current.Exe);
        Rows.ItemsSource = current.Rows;
        TargetNote.Text = current.Note;
        TargetNote.Visibility = current.Note == "" ? Visibility.Collapsed : Visibility.Visible;
        UpdateButtons();
    }

    private void Row_Changed(object sender, PropertyChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        bool can = host != null && host.Admin && !busy && current != null;
        BtnApply.IsEnabled = can && current.Rows.Any(r => r.CanChange && r.Selected);
        BtnRestore.IsEnabled = can && current.HasBackup;
        int marked = current?.Rows.Count(r => r.CanChange && r.Selected) ?? 0;
        SetHead.Note = current == null || current.Changes == 0 ? "" : L.F("отмечено {0}", marked);
        sticky.Later();
    }

    // Список без своей прокрутки: колесо мыши над ним должно прокручивать страницу.
    private void TargetList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        (Parent as UIElement ?? this).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
    }

    /// <summary>Открыть приложение производителя видеокарты (AMD Software, Intel Graphics Software). В драйвер программа не пишет.</summary>
    private void BtnLaunch_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string target || target == "" || target == "demo") return;
        try { GameLibrary.OpenAsUser(target); }
        catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), L.F("Не удалось открыть приложение: {0}", ex.Message), "GTATweaker"); }
    }

    private void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        var target = current;
        if (target == null) return;
        var rows = target.Rows.Where(r => r.CanChange && r.Selected).ToList();
        Run(() => NvidiaProfiles.Apply(target, rows), L.T("Записываю в профиль драйвера…"));
    }

    private void BtnRestore_Click(object sender, RoutedEventArgs e)
    {
        var target = current;
        if (target == null) return;
        Run(() => NvidiaProfiles.Restore(target), L.T("Возвращаю прежние значения…"));
    }

    private void Run(Func<string> action, string progress)
    {
        if (host == null || !host.Admin || busy) return;
        busy = true;
        UpdateButtons();
        Result.Text = progress;
        string keep = current?.Title;
        host.BeginBusy();
        Task.Run(() =>
        {
            string message;
            try { message = action(); }
            catch (Exception ex) { message = L.F("Не удалось: {0}", ex.Message); }
            host.Ui(() =>
            {
                host.EndBusy();
                busy = false;
                Reload(keep, message);      // состояние после записи читается из драйвера заново
            });
        });
    }
}
