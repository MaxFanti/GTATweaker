using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GTAOptimazer.Services;

namespace GTAOptimazer.Panels;

/// <summary>
/// Раздел «Монитор»: на какой частоте работает каждый экран и сколько он умеет, разрешение, цвет и HDR,
/// выбор частоты с подтверждением за 15 секунд, настройки синхронизации драйвера и Windows.
/// </summary>
public partial class DisplayPanel : UserControl, ISystemPanel
{
    private PanelHost host;
    private bool busy, loading;
    private int revision;
    private string driverApp;
    private DateTime resultAt;
    private readonly DispatcherTimer countdown = new() { Interval = TimeSpan.FromSeconds(1) };

    public DisplayPanel()
    {
        InitializeComponent();
        countdown.Tick += (_, _) => ShowPending();
        // Смена частоты, подтверждение или откат — перечитать экраны.
        IsVisibleChanged += (_, _) => { if (!IsVisible) countdown.Stop(); else ShowPending(); };
        Loaded += (_, _) => DisplayCheck.Changed += DisplayChanged;
        Unloaded += (_, _) => { DisplayCheck.Changed -= DisplayChanged; countdown.Stop(); };
    }

    private void DisplayChanged() => host?.Ui(() => { if (!busy && IsVisible) Reload(); });

    public void Attach(PanelHost h)
    {
        DisplayCheck.Init(h);           // обычно уже вызван при запуске; повторный вызов ничего не делает
        BindControls(h);
    }

    internal void BindControls(PanelHost h)
    {
        host = h;
        loading = true;
        Watch.IsChecked = h.Settings.GetBool(DisplayCheck.WatchKey, true);
        Watch.IsEnabled = h.Admin;
        loading = false;
        AdminNote.Visibility = h.Admin ? Visibility.Collapsed : Visibility.Visible;
        UpdateButtons();
    }

    public void Shown() => Reload();

    internal sealed record Snapshot(List<ScreenInfo> Screens, VrrInfo Sync, string Vendor, string DriverApp, HashSet<string> Backups);

    internal virtual Snapshot ReadDisplay()
    {
        List<ScreenInfo> screens = new();
        VrrInfo vrr = null;
        string vendor = "", app = "";
        try { screens = DisplayCheck.ReadScreens(); } catch (Exception ex) { Log.Error("Мониторы", ex); }
        try { vrr = DisplayCheck.ReadVrr(); } catch (Exception ex) { Log.Error("Синхронизация", ex); }
        try
        {
            vendor = GpuVendors.MainVendor ?? "";
            if (vrr?.Nvidia == true) vendor = "NVIDIA";
            if (vendor is "AMD" or "Intel") app = GpuVendors.FindControlApp(vendor);
        }
        catch (Exception ex) { Log.Error("Панель драйвера", ex); }
        return new(screens, vrr, vendor, app, screens.Where(s => DisplayCheck.HasBackup(s.Key)).Select(s => s.Key).ToHashSet());
    }

    private void Reload()
    {
        if (host == null || busy) return;
        int request = ++revision;
        RefreshScreens.IsEnabled = false;
        UpdateButtons();
        Task.Run(() =>
        {
            Snapshot snapshot = null;
            string error = null;
            try { snapshot = ReadDisplay(); }
            catch (Exception ex) { error = ex.Message; }
            host.Ui(() =>
            {
                if (request != revision || busy) return;
                RefreshScreens.IsEnabled = true;
                if (snapshot != null) Show(snapshot);
                else Say(Result, $"Не удалось обновить список экранов. {error}", false);
                UpdateButtons();
            });
        });
    }

    // ================================================================== экраны
    private void Show(Snapshot snapshot)
    {
        var (screens, vrr, vendor, app, backups) = snapshot;
        driverApp = app;
        bool many = screens.Count > 1;
        bool incomplete = screens.Any(s => double.IsNaN(s.Hz) || s.MaxHz == 0);
        var rows = screens.Select(s => Row(s, many, backups.Contains(s.Key))).ToList();
        Screens.ItemsSource = rows;
        NoScreens.Visibility = screens.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var low = screens.Select(s => (s, j: DisplayCheck.Judge(s.Hz, s.Rates))).Where(x => x.j.Low).ToList();
        (Pill.Text, Pill.Kind) = Pending != null ? (L.T("ждёт подтверждения"), PkKind.Accent)
            : low.Count > 0 ? (L.T("ниже возможной"), PkKind.Warn)
            : !incomplete && rows.Any(r => r.Kind == PkKind.Good) ? (L.T("максимум"), PkKind.Good) : ("", PkKind.Neutral);
        Pill.Visibility = screens.Count > 0 && Pill.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (screens.Count == 0) State.Text = L.T("Не удалось получить список экранов");
        else if (low.Count == 1)
            State.Text = many
                ? L.F("Экран {0} · {1} из {2}\u00A0Гц", low[0].s.Number, DisplayCheck.HzText(low[0].s.Hz), low[0].j.Target)
                : L.F("Доступно {1}\u00A0Гц вместо {0}\u00A0Гц", DisplayCheck.HzText(low[0].s.Hz), low[0].j.Target);
        else if (low.Count > 1) State.Text = L.F("Можно повысить частоту на {0}", Fmt.Plural(low.Count, "экране", "экранах", "экранах"));
        else if (incomplete) State.Text = L.T("Не все режимы экрана доступны");
        else if (!many)
        {
            var s0 = screens[0];
            // 164,84 Гц при максимуме 165 — это и есть 165: в заголовке круглое число, точное — ниже.
            string hz = s0.MaxHz > 0 && Math.Abs(s0.Hz - s0.MaxHz) <= 1.5 ? s0.MaxHz.ToString() : DisplayCheck.HzText(s0.Hz);
            State.Text = s0.AtNative ? L.F("Частота обновления {0}\u00A0Гц", hz)
                                     : L.F("{0}\u00A0Гц при {1}×{2}", hz, s0.Width, s0.Height);
        }
        else State.Text = L.T("На всех экранах выбрана максимальная частота");

        ShowVrr(vrr, vendor);
        ShowPending();
        var (text, at) = DisplayCheck.LastAction;
        if (text.Length > 0 && at > resultAt && (DateTime.Now - at).TotalMinutes < 30)
        {
            Say(Result, text + $" ({at:HH:mm})", true);
        }
    }

    private ScreenRow Row(ScreenInfo s, bool many, bool backup)
    {
        var (low, target) = DisplayCheck.Judge(s.Hz, s.Rates);
        string res = s.Width > 0 ? $"{s.Width}×{s.Height}" : "—";
        int current = DisplayCheck.SelectedRate(s);
        var facts = new List<Fact>
        {
            new(L.T("Родное разрешение"), !s.NativeKnown ? L.T("не прочитано") : s.AtNative ? L.F("{0}×{1} — включено", s.NativeWidth, s.NativeHeight) : $"{s.NativeWidth}×{s.NativeHeight}",
                s.NativeKnown && !s.AtNative
                    ? (s.NativeMaxHz > 0 ? L.F("Сейчас {0}: картинка растянута и менее чёткая. При родном разрешении монитор умеет до {1}\u00A0Гц.", res, s.NativeMaxHz)
                                         : L.F("Сейчас {0}: картинка растянута и менее чёткая.", res))
                    : ""),
            new("HDR", !s.HdrKnown ? L.T("не читается") : !s.HdrSupported ? L.T("не поддерживается") : s.HdrOn ? L.T("включён") : L.T("поддерживается, выключен"),
                s.HdrKnown && s.HdrSupported && !s.HdrOn ? L.T("Включается в «Параметрах» → «Система» → «Дисплей» → «Использовать HDR». В играх без поддержки HDR картинка от него не улучшится.") : ""),
            new(L.T("Подключение"), s.Connection.Length > 0 ? s.Connection : L.T("Windows не сообщает"),
                s.Encoding.Length > 0 && s.Encoding != "RGB" ? L.F("Цвет передаётся как {0}: обычно так бывает, когда кабелю не хватает пропускной способности.", s.Encoding) : ""),
        };

        string verdict, advice = "";
        Severity level;
        if (double.IsNaN(s.Hz) || s.Rates.Length == 0)
        {
            verdict = L.T("Частоту прочитать не удалось.");
            level = Severity.Info;
        }
        else if (low)
        {
            verdict = L.F("Частота ниже возможной: {0}\u00A0Гц вместо {1}\u00A0Гц.", DisplayCheck.HzText(s.Hz), target);
            advice = L.T("После обновления драйвера или смены кабеля Windows может сбросить частоту экрана.");
            level = Severity.Warn;
        }
        else
        {
            verdict = s.Rates.Length > 1 ? L.F("Частота максимальная для {0}.", res) : L.F("Монитор при {0} работает только на {1}\u00A0Гц.", res, target);
            if (!s.AtNative && s.NativeMaxHz > target)
                advice = L.F("При родном разрешении {0}×{1} монитор умеет до {2}\u00A0Гц.", s.NativeWidth, s.NativeHeight, s.NativeMaxHz);
            else if (target <= 60 && s.Connection == "HDMI")
                advice = L.T("Если монитор по паспорту умеет больше 60 Гц, подключите его по DisplayPort или кабелем HDMI 2.0 и новее: старый кабель не пропускает высокую частоту.");
            level = Severity.Ok;
        }

        string aspect = MonitorPic.Aspect(s.Width, s.Height);
        return new ScreenRow
        {
            Key = s.Key,
            Kind = level switch { Severity.Ok => PkKind.Good, Severity.Warn => PkKind.Warn, Severity.Bad => PkKind.Bad, _ => PkKind.Neutral },
            RateHint = s.Rates.Length switch
            {
                0 => "Список режимов недоступен. Проверьте параметры экрана Windows.",
                1 => "При этом разрешении доступен только один режим.",
                _ => "Выберите частоту обновления. Текущий режим выделен."
            },
            Choices = s.Rates.Select(hz => new RateChoice(s.Key, s.Number, hz, hz == current)).ToArray(),
            Label = s.Primary && many ? L.F("ЭКРАН {0} · ОСНОВНОЙ", s.Number) : L.F("ЭКРАН {0}", s.Number),
            Title = s.Title,
            NowText = DisplayCheck.HzText(s.Hz),
            NowInk = low ? Palette.Warn : Palette.Ink1,
            MaxText = s.MaxHz > 0 ? s.MaxHz.ToString() : "—",
            ResText = aspect.Length == 0 ? res : $"{res} · {aspect}",
            BitsText = s.Bits > 0 ? s.Bits.ToString() : "—",
            BitsUnit = s.Bits > 0 ? L.T("\u202Fбит") : "",
            Facts = facts,
            Verdict = verdict,
            Advice = advice,
            RestoreVisible = backup ? Visibility.Visible : Visibility.Collapsed,
        };
    }

    // ================================================================== переменная частота
    internal sealed record SyncChoice(SyncOption Option, int? Mode, string Label, bool Active)
    {
        public string Description => (Option switch
        {
            SyncOption.Gsync => "G-SYNC", SyncOption.WindowsVrr => "Переменная частота Windows", _ => "Оптимизации для оконных игр"
        }) + " · " + Label + (Active ? " · выбрано" : "");
    }

    public sealed record RateChoice(string Key, int Screen, int Hz, bool Active)
    {
        public string Label => $"{Hz}\u00a0Гц";
        public string Description => $"Экран {Screen} · {Label}" + (Active ? " · текущий режим" : "");
    }

    private void ShowVrr(VrrInfo v, string vendor)
    {
        static SyncChoice[] Choices(SyncOption option, bool? on) =>
        [
            new(option, 0, "Выкл.", on == false), new(option, 1, "Вкл.", on == true),
            new(option, null, "По умолчанию", on == null)
        ];
        static (PkKind, string) Flag(bool? on, string yes, string no) => on switch
        {
            true => (PkKind.Good, yes), false => (PkKind.Neutral, no), _ => (PkKind.Neutral, "решает Windows")
        };
        (VrrWord.Kind, VrrWord.Text) = Flag(v?.WindowsVrr, "включена", "выключена");
        (WinOptWord.Kind, WinOptWord.Text) = Flag(v?.WindowedOptimizations, "включены", "выключены");
        VrrModes.ItemsSource = Choices(SyncOption.WindowsVrr, v?.WindowsVrr);
        WindowedModes.ItemsSource = Choices(SyncOption.Windowed, v?.WindowedOptimizations);

        bool nvidia = v?.Nvidia == true || vendor == "NVIDIA";
        GsyncModes.Visibility = nvidia ? Visibility.Visible : Visibility.Collapsed;
        DriverSettings.Visibility = nvidia ? Visibility.Collapsed : Visibility.Visible;
        if (nvidia)
        {
            int mode = v?.GsyncMode ?? -2;
            GsyncModes.ItemsSource = new SyncChoice[]
            {
                new(SyncOption.Gsync, 0, "Выкл.", mode == 0),
                new(SyncOption.Gsync, 1, "Полный экран", mode == 1),
                new(SyncOption.Gsync, 2, "Экран и окно", mode == 2),
                new(SyncOption.Gsync, null, "По умолчанию", mode == -1)
            };
            SyncCard.Title = "G-SYNC в драйвере NVIDIA";
            SyncWord.Kind = mode > 0 ? PkKind.Good : PkKind.Neutral;
            SyncWord.Text = mode switch
            {
                2 => "окно и полный экран", 1 => "только полный экран", 0 => "выключен",
                -1 => "по умолчанию", _ => "режим не прочитан"
            };
            SyncCard.Text = "Режим общего профиля для всех игр. Поддержку конкретного монитора проверьте в панели NVIDIA.";
        }
        else
        {
            GsyncModes.ItemsSource = null;
            SyncCard.Title = vendor switch
            {
                "AMD" => "FreeSync в драйвере AMD", "Intel" => "Adaptive Sync в драйвере Intel",
                _ => "Переменная частота в драйвере видеокарты"
            };
            SyncWord.Kind = PkKind.Neutral;
            bool available = !string.IsNullOrEmpty(driverApp);
            SyncWord.Text = available ? "в приложении драйвера" : "панель драйвера не найдена";
            SyncCard.Text = vendor switch
            {
                "AMD" => "В AMD Software откройте «Игры» → «Дисплей» → «AMD FreeSync».",
                "Intel" => "В Intel Graphics Software откройте «Дисплей» → «Adaptive Sync».",
                _ => "Синхронизацию монитора включают в приложении производителя видеокарты."
            };
            DriverSettings.Content = available ? "Открыть панель драйвера" : "Параметры графики Windows";
        }
        SyncWhere.Text = "Выбор сохраняется сразу. «По умолчанию» возвращает управление Windows или драйверу. Поддержка зависит от монитора, драйвера и игры.";
    }

    private void OpenSettings(string target)
    {
        try { GameLibrary.OpenAsUser(target); }
        catch (Exception ex) { Say(Result, $"Не удалось открыть настройки. {ex.Message}", false); }
    }

    private void GraphicsSettings_Click(object sender, RoutedEventArgs e) => OpenSettings("ms-settings:display-advancedgraphics");
    private void DriverSettings_Click(object sender, RoutedEventArgs e) =>
        OpenSettings(string.IsNullOrEmpty(driverApp) ? "ms-settings:display-advancedgraphics" : driverApp);
    private void DisplaySettings_Click(object sender, RoutedEventArgs e) => OpenSettings("ms-settings:display-advanced");
    private void RefreshScreens_Click(object sender, RoutedEventArgs e) => Reload();

    // Операции с оборудованием отделены от кнопок, чтобы в проверке окна не менять настройки компьютера.
    internal virtual DisplayPending Pending => DisplayCheck.Pending;
    internal virtual (bool Ok, string Message) SetRate(RateChoice rate) => DisplayCheck.Apply(rate.Key, rate.Hz);
    internal virtual (bool Ok, string Message) RestoreRate(string key) => DisplayCheck.Restore(key);
    internal virtual (bool Ok, string Message) SetSync(SyncChoice choice) => DisplaySync.Apply(choice.Option, choice.Mode);
    internal virtual (bool Ok, string Message) FinishRate(bool keep)
    {
        if (keep) DisplayCheck.Confirm(); else DisplayCheck.Reject();
        return (true, DisplayCheck.LastAction.Text);
    }

    private void Option_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        switch (button.DataContext)
        {
            case RateChoice rate:
                Run(Result, $"Переключаем экран {rate.Screen} на {rate.Label}…", () => SetRate(rate));
                break;
            case SyncChoice sync:
                Run(SyncResult, "Сохраняем параметры синхронизации…", () => SetSync(sync));
                break;
        }
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ScreenRow row })
            Run(Result, "Возвращаем исходный режим…", () => RestoreRate(row.Key));
    }

    private void UpdateButtons()
    {
        bool ready = host?.Admin == true && !busy;
        bool pending = Pending != null;
        Screens.IsEnabled = GsyncModes.IsEnabled = VrrModes.IsEnabled = WindowedModes.IsEnabled =
            ready && !pending && RefreshScreens.IsEnabled;
        BtnKeep.IsEnabled = BtnReject.IsEnabled = ready && pending;
    }

    private void Say(TextBlock field, string text, bool ok)
    {
        if (field == Result) resultAt = DateTime.Now;
        field.Text = text;
        field.SetResourceReference(TextBlock.ForegroundProperty, ok ? "Ink1" : "Warn");
        field.Visibility = Visibility.Visible;
        if (IsVisible && Pending == null) Dispatcher.InvokeAsync(() => field.BringIntoView(), DispatcherPriority.Loaded);
    }

    private void Run(TextBlock field, string progress, Func<(bool Ok, string Message)> action, bool confirming = false)
    {
        if (busy || host?.Admin != true || confirming != (Pending != null)) return;
        if (!confirming)
        {
            string reason = field == Result
                ? "Частота не изменена. Переключение экрана может прервать игру. Закройте её и выберите режим снова."
                : "Синхронизация не изменена. Закройте игру и повторите выбор, чтобы новые параметры действовали со следующего запуска.";
            if (host.BlockedByGame(reason) is { } blocked) { Say(field, blocked, false); return; }
        }
        busy = true;
        ++revision;
        UpdateButtons();
        field.Text = progress;
        field.Visibility = Visibility.Visible;
        host.BeginBusy();
        Task.Run(() =>
        {
            (bool Ok, string Message) result;
            try { result = action(); }
            catch (Exception ex) { result = (false, $"Не удалось применить настройку. {ex.Message}"); }
            host.Ui(() =>
            {
                busy = false;
                host.EndBusy();
                Say(field, result.Message, result.Ok);
                ShowPending();
                Reload();
            });
        });
    }

    private void ShowPending()
    {
        var p = Pending;
        bool justApplied = p != null && PendingBox.Visibility != Visibility.Visible;
        PendingBox.Visibility = p == null ? Visibility.Collapsed : Visibility.Visible;
        if (justApplied && IsVisible) Dispatcher.InvokeAsync(() => PendingBox.BringIntoView(), DispatcherPriority.Loaded);
        if (p == null) { countdown.Stop(); return; }
        Pill.Text = L.F("ждёт подтверждения · {0} с", Math.Max(0, (int)Math.Ceiling((p.Deadline - DateTime.Now).TotalSeconds)));
        Pill.Kind = PkKind.Accent;
        Pill.Visibility = Visibility.Visible;
        int left = Math.Max(0, (int)Math.Ceiling((p.Deadline - DateTime.Now).TotalSeconds));
        PendingBox.Title = L.F("«{0}» переключён на {1}\u00A0Гц", p.Title, p.ToHz);
        PendingBox.Text = L.F("Если картинка в порядке, нажмите «Оставить». Без ответа через {0}\u00A0с вернётся {1}\u00A0Гц.", left, p.FromHz);
        UpdateButtons();
        if (IsVisible && !countdown.IsEnabled) countdown.Start();
    }

    private void Keep_Click(object sender, RoutedEventArgs e) =>
        Run(Result, "Сохраняем частоту…", () => FinishRate(true), confirming: true);

    private void Reject_Click(object sender, RoutedEventArgs e) =>
        Run(Result, "Возвращаем частоту…", () => FinishRate(false), confirming: true);

    // ================================================================== слежение
    // ------------------------------------------------------------------ битые пиксели
    private void PixelTest_Click(object sender, RoutedEventArgs e) => PixelTestWindow.Show(Window.GetWindow(this), fixer: false);

    private void PixelFix_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this), L.T("Квадрат будет быстро мигать разными цветами. Если у вас или близких бывают приступы от мигающего света — не запускайте. Запустить?"),
                L.T("GTATweaker"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        PixelTestWindow.Show(Window.GetWindow(this), fixer: true);
    }

    private void Watch_Click(object sender, RoutedEventArgs e)
    {
        if (loading || host?.Admin != true) return;
        bool on = Watch.IsChecked == true;
        Task.Run(() =>
        {
            host.Settings.SetBool(DisplayCheck.WatchKey, on);
            var values = host.Settings.Values;
            if (values != null) lock (values) host.Settings.Save(); else host.Settings.Save();
        });
    }

    // ================================================================== строки для разметки
    public sealed record Fact(string Name, string Value, string Note)
    {
        public Visibility NoteVisible => string.IsNullOrEmpty(Note) ? Visibility.Collapsed : Visibility.Visible;
    }

    public sealed class ScreenRow
    {
        public string Key { get; init; }
        public PkKind Kind { get; init; }
        public RateChoice[] Choices { get; init; }
        public string RateHint { get; init; }
        public string Label { get; init; }
        public string Title { get; init; }
        public string NowText { get; init; }
        public Brush NowInk { get; init; }
        public string MaxText { get; init; }
        public string ResText { get; init; }
        public string BitsText { get; init; }
        public string BitsUnit { get; init; }
        public List<Fact> Facts { get; init; }
        public string Verdict { get; init; }
        public string Advice { get; init; }
        public Visibility AdviceVisible => string.IsNullOrEmpty(Advice) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility RestoreVisible { get; init; }
    }
}
