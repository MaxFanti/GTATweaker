using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using GTAOptimazer.Services;

namespace GTAOptimazer.Panels;

/// <summary>
/// Раздел «Питание»: текущая схема, когда включать максимальную (только в игре / всегда / не менять), список схем на ПК.
/// Единственное место программы, где меняется схема питания (прежний переключатель «Оптимизации» перенесён сюда).
/// Выбор режима и предварительный просмотр последовательности схем стоят рядом.
/// </summary>
public partial class PowerPanel : UserControl, ISystemPanel
{
    private PanelHost host;
    private PowerState state;
    private bool switching;
    private int revision;

    /// <summary>Плитка схемы: название, чем отличается, пометка и «насколько держит частоту» (1–4).</summary>
    public sealed class SchemeVm
    {
        public string Guid { get; init; }
        public string DisplayName { get; init; } = "";
        public string Hint { get; init; } = "";
        public string Mark { get; init; } = "";
        public bool Active { get; init; }
        public int Level { get; init; }
        public Visibility MarkVisibility => string.IsNullOrEmpty(Mark) ? Visibility.Collapsed : Visibility.Visible;
    }

    private const string HighPerfGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private const string SaverGuid = "a1841308-3541-4fab-bc81-f71556f20b4a";

    public PowerPanel()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Layout();
    }

    public void Attach(PanelHost h)
    {
        host = h;
        SetModesEnabled(false);      // до первого чтения состояния
        FlowCard.Visibility = Visibility.Collapsed;
        AdminNote.Visibility = h.Admin ? Visibility.Collapsed : Visibility.Visible;
        // Схему сменила сама программа (началась или закончилась игра) — показать это сразу.
        PowerAuto.Changed += () => host.Ui(() => { if (!switching) Refresh(); });
    }

    public void Shown() => Refresh();

    /// <summary>Чтение состояния (в фоновом потоке). Вынесено, чтобы вид раздела можно было проверить на разных состояниях.</summary>
    protected virtual PowerState Load(AppSettings settings) => PowerAuto.Read(settings);

    private void Refresh()
    {
        if (host == null || switching) return;
        int request = ++revision;
        var settings = host.Settings;
        Task.Run(() =>
        {
            PowerState st = null;
            try { st = Load(settings); } catch { }
            host.Ui(() => { if (request == revision && !switching) Show(st); });
        });
    }

    // ------------------------------------------------------------------ раскладка

    /// <summary>При нехватке ширины переносим последовательность схем под переключатель.</summary>
    private void Layout()
    {
        double w = Root.ActualWidth > 0 ? Root.ActualWidth : ActualWidth;
        if (w <= 0) return;
        GV.Two(LeadGrid, ModeGrid, FlowCard, w >= 760, 16);
        if (GV.Find<UniformGrid>(SchemeList) is { } g) g.Columns = w >= 900 ? 4 : w >= 480 ? 2 : 1;
    }

    // ------------------------------------------------------------------ показ

    internal void Show(PowerState st)
    {
        state = st;
        if (st == null || st.Active == null)
        {
            State.Text = L.T("Не удалось прочитать схему питания.");
            Pill.Visibility = Visibility.Collapsed;
            OnGame.Text = "—";
            FlowCard.Visibility = Visibility.Collapsed;
            SchemeList.ItemsSource = null;
            SchemeHint.Visibility = Visibility.Collapsed;
            SchemesEmpty.Visibility = Visibility.Visible;
            Offer.Visibility = Visibility.Collapsed;
            SetModesEnabled(false);
            return;
        }

        string active = st.Active.Name;
        bool always = st.Mode == PowerAuto.ModeAlways;
        bool held = st.InGame && st.BeforeName != "";       // идёт игра, схему сменила программа
        State.Text = L.Data(active);

        // Режим включён, игра не идёт, а стоит быстрая схема: вне игр от неё только нагрев и шум.
        bool offer = st.Enabled && !st.InGame && st.ActiveIsFast && st.HasBalanced;

        // Пилюля: что сейчас происходит со схемой, одним словом.
        (Pill.Text, Pill.Kind) = held ? (GameHooks.Game.Length > 0 ? L.F("идёт игра · {0}", GameHooks.Game) : L.T("идёт игра"), PkKind.Accent)
            : offer ? (L.T("вне игры — полная скорость"), PkKind.Warn)
            : always && !st.Active.IsMax ? (L.T("схема сброшена"), PkKind.Warn)
            : always ? (L.T("всегда максимальная"), PkKind.Good)
            : st.Mode == PowerAuto.ModeGame ? (L.T("только в игре"), PkKind.Good)
            : (L.T("управляет Windows"), PkKind.Neutral);
        Pill.Visibility = Visibility.Visible;

        ModeGame.IsChecked = st.Mode == PowerAuto.ModeGame;
        ModeAlways.IsChecked = always;
        ModeOff.IsChecked = st.Mode == PowerAuto.ModeOff;
        SetModesEnabled(host.Admin && !switching);
        ModeHead.Note = L.T("Выбор применяется сразу");

        OnGame.Text = always
            ? L.T("Если Windows сбросит режим, GTATweaker попробует вернуть максимальную производительность.")
            : !st.Enabled ? L.T("Схему можно выбрать ниже в списке Windows.")
            : st.Active.IsMax && !held ? L.T("Максимальная производительность уже включена.") : "";
        OnGame.Visibility = OnGame.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowFlow(st, active, always, held);

        FlowCard.Visibility = Visibility.Visible;
        if (st.Last == null) { LastText.Text = L.T("Переключений пока нет"); LastWhen.Text = ""; }
        else { LastText.Text = st.LastText; LastWhen.Text = When(st.Last.Value); }

        Offer.Visibility = offer ? Visibility.Visible : Visibility.Collapsed;
        if (offer)
        {
            Offer.Text = L.F("Сейчас активна схема «{0}». Чтобы снизить нагрев и шум вне игры, выберите «{1}». При следующем запуске игры максимальная производительность включится автоматически.", active, st.BalancedName);
            BtnBalanced.Content = L.F("Включить схему «{0}»", st.BalancedName);
        }
        SchemeList.ItemsSource = st.Schemes.Select(s => new SchemeVm
        {
            Guid = s.Guid, DisplayName = s.DisplayName, Hint = s.Hint, Mark = s.Mark, Active = s.Active,
            Level = s.IsMax ? 4 : Same(s.Guid, HighPerfGuid) ? 3 : Same(s.Guid, SaverGuid) ? 1 : 2,
        }).ToList();
        SchemesEmpty.Visibility = st.Schemes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SchemesHead.Note = st.Schemes.Count > 0 ? Fmt.Plural(st.Schemes.Count, "схема", "схемы", "схем") : "";
        SchemeHint.Visibility = host.Admin && st.Schemes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SchemeHint.Text = always ? "Если выбрать схему без максимальной производительности, режим «Всегда» выключится."
            : st.Enabled ? "Выберите схему для работы вне игры. После выхода из игры она включится снова."
            : "Нажмите на схему, чтобы включить её сразу.";

        // Ноутбук: от батареи полная скорость быстро сажает заряд.
        var bat = FakeBattery() ?? st.Battery;
        // «Не повышаем» — только когда схема и правда не повышена; стоит быстрая — прежнее предупреждение о заряде.
        string battery = BatteryInfo.Advice(bat, st.ActiveIsFast || st.Mode != PowerAuto.ModeOff, held: st.Mode != PowerAuto.ModeOff && !st.ActiveIsFast);
        BatteryNote.Visibility = battery == "" ? Visibility.Collapsed : Visibility.Visible;
        BatteryNote.Text = battery;
        BatteryNote.Kind = bat.OnBattery ? PkKind.Warn : PkKind.Neutral;
        Layout();
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Цепочка «сейчас → в игре → после игры»; если схема не меняется — одно звено.</summary>
    private void ShowFlow(PowerState st, string active, bool always, bool held)
    {
        Flow.Visibility = Visibility.Visible;
        string a, b, c, capA, capB, capC;
        if (held) { capA = L.T("До игры"); a = st.BeforeName; capB = L.T("Сейчас в игре"); b = active; capC = L.T("После выхода"); c = st.BeforeName; }
        else if (st.Enabled && !st.Active.IsMax && !always) { capA = L.T("Сейчас"); a = active; capB = L.T("В игре"); b = st.MaxName; capC = L.T("После выхода"); c = active; }
        else if (always && !st.Active.IsMax) { capA = L.T("Сейчас"); a = active; capB = L.T("В игре"); b = st.MaxName; capC = L.T("После выхода"); c = st.MaxName; }
        else
        {
            // Схема не меняется: одно звено.
            FlowCapB.Text = L.T("В игре и после выхода");
            FlowNameB.Text = L.Data(active);
            Paint(st.Active.IsMax);
            FlowA.Visibility = FlowC.Visibility = FlowArrow1.Visibility = FlowArrow2.Visibility = Visibility.Collapsed;
            return;
        }
        FlowA.Visibility = FlowC.Visibility = FlowArrow1.Visibility = FlowArrow2.Visibility = Visibility.Visible;
        FlowCapA.Text = capA; FlowNameA.Text = L.Data(a);
        FlowCapB.Text = capB; FlowNameB.Text = L.Data(b);
        FlowCapC.Text = capC; FlowNameC.Text = L.Data(c);
        Paint(true);

        void Paint(bool accent)
        {
            FlowCapB.SetResourceReference(TextBlock.ForegroundProperty, accent ? "Accent" : "Ink3");
            FlowNameB.SetResourceReference(TextBlock.ForegroundProperty, accent ? "Accent" : "Ink1");
            FlowNodeB.SetResourceReference(Border.BorderBrushProperty, accent ? "Accent" : "Line");
        }
    }

    /// <summary>Для снимков раздела при проверке на настольном ПК: GTAOPTIMAZER_FAKE_BATTERY=«1|1|42» (батарея есть|от батареи|заряд).</summary>
    private static BatteryInfo? FakeBattery()
    {
        var p = (Environment.GetEnvironmentVariable("GTAOPTIMAZER_FAKE_BATTERY") ?? "").Split('|');
        if (p.Length < 3) return null;
        return new BatteryInfo { HasBattery = p[0] == "1", OnBattery = p[1] == "1", Percent = int.TryParse(p[2], out int v) ? v : -1 };
    }

    private void SetModesEnabled(bool on) =>
        SchemeList.IsEnabled = BtnBalanced.IsEnabled = ModeGame.IsEnabled = ModeAlways.IsEnabled = ModeOff.IsEnabled = on;

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (host == null || !host.Admin || switching) return;
        string mode = sender == ModeAlways ? PowerAuto.ModeAlways : sender == ModeGame ? PowerAuto.ModeGame : PowerAuto.ModeOff;
        if (state != null && state.Mode == mode) return;
        Switch(() => PowerAuto.SetMode(host, mode));
    }

    private void Scheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SchemeVm scheme }) SelectScheme(scheme.Guid);
    }

    private void BtnBalanced_Click(object sender, RoutedEventArgs e) => SelectScheme(PowerAuto.BalancedGuid);

    private void SelectScheme(string guid)
    {
        if (host?.Admin != true || switching) return;
        if (host.BlockedByGame(PowerAuto.SwitchBlocked) is string blocked) { Say(blocked); return; }
        Switch(() => ActivateScheme(guid));
    }

    protected virtual string ActivateScheme(string guid) => PowerAuto.SelectScheme(host, guid).Message;

    private void Switch(Func<string> action)
    {
        switching = true;
        ++revision;
        SetModesEnabled(false);
        Say("Применяем настройки питания…");
        host.BeginBusy();
        Task.Run(() =>
        {
            string message;
            try { message = action(); }
            catch (Exception ex) { message = L.F("Не удалось изменить питание. {0}", ex.Message); }
            host.Ui(() =>
            {
                host.EndBusy();
                switching = false;
                Say(message);
                Refresh();
            });
        });
    }

    /// <summary>Итог действия под плитками; пока сказать нечего, строка места не занимает.</summary>
    private void Say(string text)
    {
        Result.Text = text;
        Result.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>«сегодня, 21:40», «вчера, 09:05», «18 ноября, 21:40».</summary>
    private static string When(DateTime t)
    {
        int days = (DateTime.Today - t.Date).Days;
        return days == 0 ? L.F("сегодня, {0:HH:mm}", t) : days == 1 ? L.F("вчера, {0:HH:mm}", t)
            : t.ToString(L.Pick("d MMMM, HH:mm", "MMMM d, HH:mm"), L.Culture);
    }
}
