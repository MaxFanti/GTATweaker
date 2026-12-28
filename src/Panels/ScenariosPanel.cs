using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using GTAOptimazer.Services;

namespace GTAOptimazer.Panels;

/// <summary>
/// Общие действия при запуске игры, выбор монитора и исключения для отдельных игр.
/// </summary>
public sealed class ScenariosPanel : UserControl, ISystemPanel
{
    private PanelHost host;
    private readonly StackPanel root = new();
    private readonly TextBlock verdict = new() { Text = L.T("Читаю настройки экранов…") };
    private readonly StatusPill pill = new() { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly CheckBox screenOn = Bits.Toggle(L.T("Выключить второй монитор"), false);
    private readonly CheckBox hzOn = Bits.Toggle(L.T("Поднять частоту до максимума"), false);
    private readonly CheckBox awakeOn = Bits.Toggle(L.T("Не гасить экран"), false);
    private readonly ComboBox screenBox = Bits.Combo(double.NaN, L.T("Какой монитор выключать"));
    private readonly TextBlock hzText = Bits.Body("", 13), screenNote = Bits.Caption(""), last = Bits.Body("", 13.5);
    private readonly StackPanel games = new();
    private RadioButton forAll, onlyMarked;
    private List<ScreenInfo> screens = new();
    private bool loading;
    private readonly StackPanel pick = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock hint = Bits.Caption("");

    public ScenariosPanel()
    {
        var (seg, items) = Bits.Seg("SceneWho", L.T("Все игры"), L.T("Только выбранные"));
        forAll = items[0]; onlyMarked = items[1];
        var summary = new DockPanel();
        seg.VerticalAlignment = VerticalAlignment.Center;
        seg.Margin = new Thickness(16, 0, 0, 0);
        DockPanel.SetDock(seg, Dock.Right);
        summary.Children.Add(seg);
        var status = new StackPanel();
        var top = new WrapPanel();
        verdict.SetResourceReference(StyleProperty, "SystemValue");
        top.Children.Add(verdict);
        top.Children.Add(pill);
        status.Children.Add(top);
        var reset = Bits.Caption(L.T("Через 5 секунд после выхода из игры GTATweaker вернёт исходные настройки."));
        reset.SetResourceReference(StyleProperty, "SystemHint");
        reset.Margin = new Thickness(0, 5, 0, 0);
        status.Children.Add(reset);
        summary.Children.Add(status);
        var banner = new Border { Child = summary };
        banner.SetResourceReference(StyleProperty, "SystemSummary");
        root.Children.Add(banner);
        root.Children.Add(new Callout { Margin = new Thickness(0, 14, 0, 0), Text = L.T("Для изменения частоты и отключения монитора нужны права администратора.") });

        root.Children.Add(Bits.Head(L.T("Действия при запуске")));
        var actions = new UniformGrid { Columns = 3 };
        screenBox.HorizontalAlignment = HorizontalAlignment.Stretch;
        pick.Children.Add(screenBox);
        var screenMore = new StackPanel();
        screenMore.Children.Add(pick);
        screenMore.Children.Add(screenNote);
        actions.Children.Add(ActionCard("monitor", L.T("Второй монитор"), screenOn,
            L.T("Отключить выбранный монитор до выхода из игры."), screenMore));
        actions.Children.Add(ActionCard("sync", L.T("Частота экрана"), hzOn,
            L.T("Установить максимальную частоту основного монитора."), hzText));
        actions.Children.Add(ActionCard("clock", L.T("Не гасить экран"), awakeOn,
            L.T("Приостановить таймеры сна и отключения экрана до выхода из игры.")));
        root.Children.Add(actions);
        SizeChanged += (_, _) => GV.Cols(actions, ActualWidth >= 820 ? 3 : 1, 12);
        root.Children.Add(Bits.Head(L.T("Настройки отдельных игр")));
        hint.SetResourceReference(StyleProperty, "SystemHint");
        hint.Margin = new Thickness(0, 0, 0, 10);
        root.Children.Add(hint);
        root.Children.Add(Bits.CardBox(games, new Thickness(18, 8, 18, 8)));
        root.Children.Add(Bits.Head(L.T("Последнее срабатывание")));
        root.Children.Add(last);
        Content = root;

        screenOn.Click += (_, _) => Save();
        hzOn.Click += (_, _) => Save();
        awakeOn.Click += (_, _) => Save();
        screenBox.SelectionChanged += (_, _) =>
        {
            if (loading) return;
            if (screenBox.SelectedItem != null) screenNote.Visibility = Visibility.Collapsed;
            Save();
        };
        forAll.Click += (_, _) => { Save(); FillGames(); };
        onlyMarked.Click += (_, _) => { Save(); FillGames(); };
    }

    private static Border ActionCard(string icon, string title, CheckBox toggle, string text, UIElement extra = null)
    {
        var row = new DockPanel();
        toggle.VerticalAlignment = VerticalAlignment.Center;
        toggle.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(toggle, Dock.Right);
        row.Children.Add(toggle);
        row.Children.Add(new GameIcon { Kind = icon, Margin = new Thickness(0, 0, 10, 0) });
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(StyleProperty, "PkCardTitle");
        row.Children.Add(label);
        var content = new StackPanel();
        content.Children.Add(row);
        var description = Bits.Caption(text);
        description.SetResourceReference(StyleProperty, "SystemHint");
        description.Margin = new Thickness(0, 12, 0, 8);
        content.Children.Add(description);
        if (extra != null) content.Children.Add(extra);
        return Bits.CardBox(content, new Thickness(16));
    }

    public void Attach(PanelHost h)
    {
        host = h;
        foreach (var c in root.Children.OfType<Callout>()) c.Visibility = h.Admin ? Visibility.Collapsed : Visibility.Visible;
        screenOn.IsEnabled = hzOn.IsEnabled = screenBox.IsEnabled = awakeOn.IsEnabled = forAll.IsEnabled = onlyMarked.IsEnabled = false;
    }

    public void Shown()
    {
        if (host == null) return;
        Task.Run(() => DisplayCheck.ReadScreens()).ContinueWith(t => host.Ui(() => { screens = t.IsCompletedSuccessfully ? t.Result : new(); Load(); }));
    }

    internal void Load()
    {
        loading = true;
        var s = host.Settings;
        string key = s.Get(GameScenario.ScreenKey, "");
        var others = screens.Where(x => !x.Primary).ToList();
        screenBox.Items.Clear();
        foreach (var x in others) screenBox.Items.Add(new ComboBoxItem { Content = L.F("Экран {0} · {1} · {2}×{3}, {4} Гц", x.Number, x.Title, x.Width, x.Height, DisplayCheck.HzText(x.Hz)), Tag = x.Key });
        int at = others.FindIndex(x => x.Key == key);
        screenBox.SelectedIndex = at >= 0 ? at : key.Length > 0 ? -1 : 0;     // сохранённый монитор сейчас не подключён — не подменять чужим
        screenOn.IsChecked = key.Length > 0;
        screenNote.Text = others.Count == 0 ? L.T("Нет дополнительного монитора.")
            : key.Length > 0 && at < 0 ? L.T("Сохранённый монитор не подключён.") : "";
        screenNote.Visibility = screenNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        pick.Visibility = others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        screenOn.IsEnabled = screenBox.IsEnabled = host.Admin && others.Count > 0;
        hzOn.IsEnabled = host.Admin;
        awakeOn.IsEnabled = forAll.IsEnabled = onlyMarked.IsEnabled = true;

        var main = screens.FirstOrDefault(x => x.Primary);
        hzText.Text = main == null ? L.T("Нет данных об основном мониторе.")
            : L.F("Сейчас {0} Гц  ·  до {1} Гц", DisplayCheck.HzText(main.Hz), main.MaxHz);
        hzOn.IsChecked = s.GetBool(GameScenario.HzKey);
        awakeOn.IsChecked = s.GetBool(GameScenario.AwakeKey);
        (s.GetBool(GameScenario.OnlyMarkedKey) ? onlyMarked : forAll).IsChecked = true;
        loading = false;
        FillGames();
        Status();
        last.Text = GameScenario.LastText.Length > 0 ? GameScenario.LastText : L.T("Сценарий ещё не срабатывал.");
    }

    private void Save()
    {
        if (loading || host == null) return;
        var s = host.Settings;
        string kept = s.Get(GameScenario.ScreenKey, "");
        if (screenOn.IsChecked != true) s.Set(GameScenario.ScreenKey, "");
        else if (screenBox.SelectedItem is ComboBoxItem it) s.Set(GameScenario.ScreenKey, (string)it.Tag);
        else s.Set(GameScenario.ScreenKey, kept);                              // монитор не выбран (отключён) — оставляем прежний
        s.SetBool(GameScenario.HzKey, hzOn.IsChecked == true);
        s.SetBool(GameScenario.AwakeKey, awakeOn.IsChecked == true);
        s.SetBool(GameScenario.OnlyMarkedKey, onlyMarked.IsChecked == true);
        s.Save();
        Status();
    }

    private void Status()
    {
        int n = (screenOn.IsChecked == true ? 1 : 0) + (hzOn.IsChecked == true ? 1 : 0) + (awakeOn.IsChecked == true ? 1 : 0);
        verdict.Text = n == 0 ? L.T("Сценарий выключен") : L.T("Сценарий запуска игры");
        pill.Text = L.F("Включено {0} из 3", n);
        pill.Kind = n == 0 ? PkKind.Neutral : PkKind.Good;
    }

    /// <summary>Строки игр: своя настройка второго монитора и частоты — «как для всех», «да» или «нет».</summary>
    private void FillGames()
    {
        games.Children.Clear();
        hint.Text = onlyMarked.IsChecked == true
            ? L.T("Выберите игру, указав для неё отключение монитора или повышение частоты. Сработают только включённые выше действия.")
            : L.T("Общие правила действуют для всех игр. Здесь можно задать исключения.");
        var names = host.GameNames().Take(12).ToList();
        hint.Visibility = names.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (names.Count == 0) { games.Children.Add(Bits.Body(L.T("Игры не найдены. Проверьте поиск в группе Windows → «Программы» → «Игры»."), 13)); return; }
        var head = Row(Bits.Caption(L.T("Игра")), Bits.Caption(L.T("Второй монитор")), Bits.Caption(L.T("Частота")));
        games.Children.Add(head);
        string def = onlyMarked.IsChecked == true ? L.T("не трогать") : L.T("как для всех");
        foreach (var g in names)
        {
            var title = Bits.Body(g, 13.5); title.VerticalAlignment = VerticalAlignment.Center;
            games.Children.Add(Row(title, Choice(g, "screen", def, L.T("выключать"), L.T("оставить включённым")), Choice(g, "hz", def, L.T("поднимать"), L.T("не трогать"))));
        }
    }

    private ComboBox Choice(string game, string what, string def, string yes, string no)
    {
        var c = Bits.Combo(200, game + " — " + (what == "screen" ? L.T("Второй монитор") : L.T("Частота")));
        c.Items.Add(def); c.Items.Add(yes); c.Items.Add(no);
        c.SelectedIndex = GameScenario.GameValue(host.Settings, game, what) switch { "1" => 1, "0" => 2, _ => 0 };
        c.SelectionChanged += (_, _) => GameScenario.SetGameValue(host.Settings, game, what, c.SelectedIndex switch { 1 => "1", 2 => "0", _ => "" });
        c.IsEnabled = host.Admin;
        return c;
    }

    private static Grid Row(FrameworkElement a, FrameworkElement b, FrameworkElement c)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        Grid.SetColumn(b, 1); Grid.SetColumn(c, 2);
        g.Children.Add(a); g.Children.Add(b); g.Children.Add(c);
        return g;
    }
}
