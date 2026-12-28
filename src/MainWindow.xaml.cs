using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GTAOptimazer.Services;

namespace GTAOptimazer;

public partial class MainWindow : Window
{
    private readonly Metrics metrics = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly DispatcherTimer gameNoticeTimer = new() { Interval = TimeSpan.FromSeconds(8) };

    private void ShowGameNotice(GameNotice notice)
    {
        gameNoticeTimer.Stop();
        GameNoticeHeading.Text = notice.Heading;
        GameNoticeReason.Text = notice.Reason;
        GameNoticeBox.Visibility = Visibility.Visible;
        gameNoticeTimer.Start();
    }

    private void DismissGameNotice(object sender, EventArgs e)
    {
        gameNoticeTimer.Stop();
        GameNoticeBox.Visibility = Visibility.Collapsed;
    }
    private readonly bool admin = Shell.IsAdmin();

    private readonly ObservableCollection<ProcVm> procs = new();
    private readonly ObservableCollection<DriveVm> drives = new();
    private readonly ObservableCollection<DiagItem> diagAttention = new(), diagInfo = new(), diagOk = new();
    private List<CleanItem> cleanAll;
    private readonly ObservableCollection<CleanItem> cleanShown = new(), cleanEmpty = new();

    private readonly ObservableCollection<StartupItem> startup = new();
    private volatile IReadOnlyList<GameSession> sessions = SessionStore.Load();

    private readonly AppSettings settings = AppSettings.Load();
    private readonly NetMonitor net = new();
    private readonly SessionRecorder recorder = new();
    private readonly GtaLag gtaLag = new();
    private TrayIcon tray;
    private Alerts alerts;

    // Индексы страниц в pages и navigation.
    private const int PgOverview = 0, PgSocial = 1, PgTweaks = 2, PgDiag = 3, PgClean = 4, PgNet = 5, PgSystem = 6;

    private FrameworkElement[] pages;
    private RadioButton[] navigation;
    private int page, tick, busy;
    private bool scanned, disksShown, exiting, detecting, startupLoaded, watching;
    private volatile DetectedGame detectedGame;
    private long nextDetect, nextFullDetect;      // Environment.TickCount64: следующий поиск игры и следующий полный проход во время игры

    /// <summary>Скрытый запуск (автозапуск): окно ещё за краем экрана.</summary>
    private bool startingHidden;
    private readonly Action placeWindow;

    public MainWindow() : this(false) { }

    // Проверка разметки создаёт только дерево WPF, без трея, опроса устройств и обработчиков запуска.
    private MainWindow(bool layoutOnly)
    {
        InitializeComponent();
        gameNoticeTimer.Tick += DismissGameNotice;
        InitUpdateMenu();
        pages = new FrameworkElement[] { PageOverview, PageSocial, PageTweaks, PageDiag, PageClean, PageNet, PageSystem };
        navigation = [OverviewTab, SocialTab, TweaksTab, DiagTab, CleanTab, NetTab, SystemTab];
        if (layoutOnly) return;
        placeWindow = WindowFit.AttachMain(this, settings, () => startingHidden);
        foreach (var p in pages) p.RenderTransform = new TranslateTransform();

        Motion.Init(this);
        Motion.AmbientEnabled = settings.Get(AnimKey) != "off";
        Motion.Changed += UpdateActivity;
        UpdateRamSelection();
        UpdateCloseButton();

        for (int i = 0; i < 6; i++) procs.Add(new ProcVm());
        ProcList.ItemsSource = procs;
        DriveList.ItemsSource = drives;
        DiagAttention.ItemsSource = diagAttention;
        DiagInfo.ItemsSource = diagInfo;
        DiagOk.ItemsSource = diagOk;

        LoadCleanItems();
        BuildCleanDrives();
        CleanList.ItemsSource = cleanShown;
        CleanEmptyList.ItemsSource = cleanEmpty;

        StartupList.ItemsSource = startup;
        StartupList.IsEnabled = admin;

        // Значок у часов: программа продолжает работать в фоне.
        tray = new TrayIcon(settings);
        tray.ShowRequested += ShowFromTray;
        tray.ExitRequested += () =>
        {
            if (GraphicsEditor.Pending > 0)
            {
                ShowFromTray();
                if (!ConfirmDiscard(true)) return;
            }
            exiting = true;
            Close();
        };
        tray.SettingsChanged += ApplyFpsSetting;
        LagPanel.RecordFpsChanged += SetRecordFps;
        recorder.SummarySaved += list => sessions = list;
        tray.CloseModeChanged += UpdateCloseButton;
        // Пульт с телефона переключает запись FPS тем же путём, что меню у часов.
        Services.Remote.SetRecordFps = SetRecordFps;
        // Телефон управляет мышью: значок с точкой, уведомление «Стоп» и Ctrl+Alt+Pause (план 5а).
        Panels.InputNotice.Watch(tray, ShowFromTray);
        alerts = new Alerts(tray, settings);
        ApplyFpsSetting();
        UpdateWatchText();
        net.Sampled += () => Dispatcher.BeginInvoke(new Action(UpdateNetPage));

        StateChanged += (_, _) => OnStateChanged();
        // Окно показали — показания видеокарты нужны сразу (в покое они снимаются редко), а не через такт.
        IsVisibleChanged += (_, _) => { if (IsVisible && !startingHidden) { heavyDeferred = false; metrics.Interest = true; metrics.Shown = true; } };
        SizeChanged += (_, _) => { if (busy > 0) UpdateActivity(); };
        Loaded += OnLoaded;
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            closed = true;
            gameNoticeTimer.Stop();
            StopUpdates();
            FlushForShutdown(resume: false);
            PhoneServer.Stop();
            net.Dispose(); metrics.Dispose(); tray.Dispose();
            try { Application.Current?.Shutdown(); } catch (InvalidOperationException) { /* уже завершается */ }
        };

        // Сеансы трассировки «GTAOptimazer…», оставшиеся от упавших прошлых запусков, — убрать (свои живые не трогаются).
        if (admin) Task.Run(() => { try { EtwSessions.CleanupStale(); } catch (Exception ex) { Log.Error("уборка сеансов трассировки", ex); } });
        metrics.Start();
        net.Start();
        timer.Tick += (_, _) => OnTick();
        timer.Start();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateSheetNo();
        InitOverview();
        BindEditor(ChangeGta, GtaTargets.Local);
        Activated += (_, _) => { if (page == PgOverview) GraphicsEditor.Refresh(); };
        InitUpkeep();
        InitGameDetection();
        InitSystem();
        InitHealth();       // оценка здоровья ПК и «Почему тормозит» (MainWindow.Health.cs)
        if (ShotProcs == null) _ = CheckUpdatesAsync(startup: true);
        // Компьютер выключился посреди перезапуска сетевой карты — она осталась бы выключенной навсегда.
        if (admin) _ = Task.Run(() => { try { NetPower.RecoverAfterCrash(); } catch (Exception ex) { Log.Error("сетевая карта после сбоя", ex); } });
        UpdateOverview();
        UpdateCleanSelection();
    }

    private void BtnFullScan_Click(object sender, RoutedEventArgs e) => ShowScan();

    private void ShowScan()
    {
        var w = new ScanWindow { Owner = this };
        w.Completed += _ =>
        {
            if (settings.FirstScanDone) return;
            settings.FirstScanDone = true;
            settings.Save();
        };
        w.Show();
    }

    private void ApplyFpsSetting()
    {
        recorder.RecordFps = admin && settings.RecordFps;
        if (LagPanel.IsVisible) LagPanel.Refresh(gtaLag, admin, settings.RecordFps);
    }

    // ================================================================== трей
    /// <summary>Выход по просьбе установщика: окно закрывается по-настоящему, без «свернуть к часам» и подсказки.</summary>
    public void PrepareExit() => exiting = true;

    /// <summary>
    /// При выходе остановить игровые замеры, вернуть временные настройки игры и отдать вентиляторы драйверу.
    /// Повторный вызов безопасен. resume — продолжить работу после (выход из Windows могли отменить).
    /// </summary>
    public void FlushForShutdown(bool resume)
    {
        timer.Stop();
        gtaLag.Finish();
        try { recorder.Stop(); } catch (Exception ex) { Log.Error("выход: остановка игровых замеров", ex); }
        try { hookChain.Wait(3000); } catch { }        // события, поставленные в очередь раньше, — до «игра закончилась»
        try { GameHooks.RaiseEnded(wait: true); } catch (Exception ex) { Log.Error("выход: возврат игровых настроек", ex); }
        try { Lighting.Shutdown(); } catch (Exception ex) { Log.Error("выход: подсветка", ex); }
        try { FanControl.Shutdown(); } catch (Exception ex) { Log.Error("выход: вентиляторы", ex); }     // вентиляторы видеокарты — снова драйверу
        if (resume)
        {
            timer.Start();
            // Выход из Windows могли отменить (программа с несохранённым документом, пользователь нажал «Отмена»): если через
            // 30 секунд программа всё ещё работает, вентиляторы снова идут по выбранному режиму, а не остаются у драйвера.
            var again = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            again.Tick += (_, _) =>
            {
                again.Stop();
                if (!closed) { try { FanControl.Resume(); } catch (Exception ex) { Log.Error("вентиляторы после отменённого выхода", ex); } }
            };
            again.Start();
        }
    }

    /// <summary>Окно закрыто (программа выходит): отложенное продолжение работы после выхода из Windows уже не нужно.</summary>
    private bool closed;

    // События «игра началась / закончилась» уходят службам строго по очереди: при смене игры за один такт «закончилась» для
    // прежней должна отработать раньше, чем «началась» для новой (обработчики GameHooks идут в фоне).
    private Task hookChain = Task.CompletedTask;

    private void QueueHooks(Action raise) =>
        hookChain = hookChain.ContinueWith(_ => { try { raise(); } catch (Exception ex) { Log.Error("игровые события", ex); } }, TaskScheduler.Default);

    private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (exiting) return;
        if (!settings.CloseToTray)
        {
            if (GraphicsEditor.Pending > 0 && !ConfirmDiscard(true)) e.Cancel = true;
            return;
        }
        // Крестик прячет окно к часам: запись сессий и предупреждения продолжают работать.
        e.Cancel = true;
        Hide();
        if (!settings.TrayHintShown)
        {
            settings.TrayHintShown = true; settings.Save();
            tray.Notify("GTATweaker продолжает работать", "Для полного выхода нажмите правой кнопкой на значок рядом с часами и выберите «Выход».");
        }
    }

    /// <summary>
    /// Автозапуск (--minimized): окно не показывается, но один раз проходит загрузку невидимым — за краем экрана, без кнопки
    /// на панели задач. Службы запускаются до первого открытия окна.
    /// </summary>
    public void StartHidden()
    {
        var (inTaskbar, activated) = (ShowInTaskbar, ShowActivated);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000; Top = -32000;
        startingHidden = true;
        heavyDeferred = true;
        Motion.StartedHidden();
        ShowInTaskbar = false; ShowActivated = false;
        RoutedEventHandler done = null;
        done = (_, _) =>
        {
            Loaded -= done;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Hide();
                ShowInTaskbar = inTaskbar; ShowActivated = activated;
                // Теперь — на своё место: по центру рабочей области основного монитора или там, где окно оставили.
                startingHidden = false;
                var area = SystemParameters.WorkArea;
                Left = area.Left + Math.Max(0, (area.Width - ActualWidth) / 2);
                Top = area.Top + Math.Max(0, (area.Height - ActualHeight) / 2);
                placeWindow();
                metrics.Interest = false;
                metrics.Shown = false;
                TrimAfterHiddenStart();
                AfterAutostart();       // значок у часов — ещё раз, и один раз подсказка, где он (MainWindow.Autostart.cs)
            }), System.Windows.Threading.DispatcherPriority.Background);
        };
        Loaded += done;
        Show();
    }

    /// <summary>
    /// Автозапуск в трей: окно один раз строилось невидимым, и его страницы, чертежи и поверхности отрисовки остались в рабочем
    /// наборе (≈100 МБ). Через 30 с, если окно так и не открыли, Windows забирает неиспользуемые страницы памяти программы
    /// (SetProcessWorkingSetSize −1, −1: ничего не освобождается и не ломается — нужное вернётся с диска или из кэша при открытии).
    /// Один раз за запуск.
    /// </summary>
    private void TrimAfterHiddenStart()
    {
        var once = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        once.Tick += (_, _) =>
        {
            once.Stop();
            if (!Hidden || closed || recorder.IsRecording) return;     // игра уже идёт — не трогать память посреди неё
            try { SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1); }
            catch (Exception ex) { Log.Info("память после запуска в трей: " + ex.Message); }
        };
        once.Start();
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    /// <summary>Запуск в трей: тяжёлое чтение паспорта железа (WMI) отложено, пока окно не откроют (не дольше 25 с).</summary>
    private volatile bool heavyDeferred;

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        UpdateOverview();
    }

    private void OnUi(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.BeginInvoke(action);
    }

    // ================================================================== окно
    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void UpdateCloseButton()
    {
        CloseButton.ToolTip = settings.CloseToTray ? "Свернуть в трей" : "Закрыть GTATweaker";
        System.Windows.Automation.AutomationProperties.SetName(CloseButton, (string)CloseButton.ToolTip);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void OnStateChanged()
    {
        // Развёрнутое окно с собственным заголовком выступает за край экрана на толщину рамки.
        Root.Padding = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
        // Подсказка и имя для экранного диктора — по состоянию окна.
        MaxButton.ToolTip = WindowState == WindowState.Maximized ? L.T("Восстановить") : L.T("Развернуть");
        System.Windows.Automation.AutomationProperties.SetName(MaxButton, (string)MaxButton.ToolTip);
        if (WindowState != WindowState.Minimized) { metrics.Interest = true; metrics.Shown = true; UpdateOverview(); }   // после сворачивания сразу показать свежие данные
    }

    // ================================================================== вкладки
    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (pages == null) return;   // окно ещё создаётся
        int index = Array.IndexOf(navigation, (RadioButton)sender);
        if (index < 0 || index == page) return;

        int old = page;
        if (old == PgNet) net.Active = false;
        page = index;
        for (int i = 0; i < pages.Length; i++) pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        // Новая страница проявляется и приезжает с той стороны, куда двинулись по вкладкам.
        Motion.Reveal(pages[index], 0, index > old ? 12 : -12, Motion.Fast, Motion.Normal);
        UpdateSheetNo();

        switch (index)
        {
            case PgOverview: GraphicsEditor.Refresh(); UpdateOverview(); ShowHealth(); break;
            case PgNet: net.Active = true; UpdateNetPage(); ShowNetChecks(); break;
            case PgDiag: LoadBoot(); LoadStability(); break;
            case PgTweaks: RefreshRamProcesses(); break;
            case PgSystem: OpenSystem(); break;
        }
    }

    /// <summary>Переключить вкладку из кода (выбор радиокнопки запустит обычный переход).</summary>
    private void SelectTab(int index)
    {
        if (index == PgOverview) ShowHome();
        else if (index >= 0 && index < navigation.Length) navigation[index].IsChecked = true;
    }

    private void UpdateSheetNo()
    {
        bool tools = page is >= PgTweaks and <= PgSystem;
        if (tools)
        {
            toolSelection = page;
            ToolsTab.IsChecked = true;
        }
        else
            navigation[toolSelection].IsChecked = false;
        bool editor = page == PgOverview && expanded == HomeSection.Graphics;
        ToolStrip.Visibility = tools ? Visibility.Visible : Visibility.Collapsed;
        SubBar.Visibility = tools || (editor && GraphicsEditor.Ready) ? Visibility.Visible : Visibility.Collapsed;
        GraphicsStrip.Visibility = FilterBox.Visibility = editor ? Visibility.Visible : Visibility.Collapsed;
        PageHeading.Visibility = DetailsToolbar.Visibility = page == PgOverview && expanded is HomeSection.Hardware or HomeSection.Lag
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateMainAction();
        SheetNo.Text = (page, expanded) switch
        {
            (PgOverview, HomeSection.Graphics) => "Ручные настройки графики",
            (PgOverview, HomeSection.Hardware) => "Мой компьютер",
            (PgOverview, HomeSection.Lag) => "Почему лагает GTA?",
            _ => navigation[page].Content.ToString()
        };
    }

    private const string AnimKey = "ui.anim";

    private void BeginBusy() { busy++; UpdateActivity(); }
    private void EndBusy()
    {
        busy = Math.Max(0, busy - 1);
        UpdateActivity();
        if (busy == 0) UpdateCleanSelection();
    }

    private void UpdateActivity()
    {
        var shift = (TranslateTransform)ActivityBar.RenderTransform;
        double w = ActivityHost.ActualWidth;
        if (busy == 0 || w <= 0)
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            ActivityBar.Opacity = 0;
            return;
        }
        if (!Motion.On)
        {
            // Без анимации: неподвижная линия на всю ширину, пока идёт работа.
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            shift.X = 0; ActivityBar.Width = w; ActivityBar.Opacity = 0.6;
            return;
        }
        ActivityBar.Width = w * 0.25; ActivityBar.Opacity = 1;
        var run = new DoubleAnimation(-w * 0.25, w, TimeSpan.FromMilliseconds(1100)) { EasingFunction = Motion.InOut, RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(run, 30);
        shift.BeginAnimation(TranslateTransform.XProperty, run);
    }

    // ================================================================== обзор
    // Последние показания: снимаются по таймеру, а отрисовываются только когда окно видно.
    private double load = double.NaN, ghz = double.NaN, total, avail;
    private GpuSample gpu = new();
    private bool gpuOk, diskViewShown;

    private bool Hidden => !IsVisible || WindowState == WindowState.Minimized;

    /// <summary>Такт таймера (раз в 1,5 с): снять показания, обновить состояние игры и предупреждения, затем экран.</summary>
    private void OnTick()
    {
        tick++;
        // Кто смотрит на показания: окно, панель или пульт телефона, полноэкранная программа,
        // которую поиск по поведению проверяет на «игру». Никто и игры нет —
        // видеокарта опрашивается редко, nvidia-smi стоит, частота процессора не читается (Metrics.Interest).
        bool inGame = recorder.IsRecording || detectedGame != null;
        bool looked = !Hidden || PanelHub.Watched().Count > 0 || PhoneServer.Watching || GameFinder.FullscreenCandidate;
        metrics.Interest = looked;
        // Главное окно на экране: только тогда на гибридном ноутбуке будится отдельная видеокарта.
        metrics.Shown = !Hidden;
        (load, ghz) = metrics.ReadCpu(wantGhz: looked || inGame);
        gpu = metrics.Gpu;
        // У AMD/Intel температуры нет, но загрузка есть. В покое показание живёт дольше: видеокарта опрашивается реже.
        gpuOk = (DateTime.Now - gpu.At).TotalSeconds < metrics.GpuMaxAgeSeconds && (!double.IsNaN(gpu.Temp) || !double.IsNaN(gpu.Load));
        (total, avail) = Metrics.ReadRam();

        // Поиск запущенной игры — в фоне: перебор процессов не должен задерживать интерфейс. Окно открыто или идёт игра — раз в 4,5 с,
        // окно у часов — раз в 6 с (на батарее — 12 с). Во время игры — только проверка, жив ли её процесс; полный проход
        // (другая игра тяжелее, смена игры) — раз в 30 с или сразу, как только процесс игры завершился.
        long nowMs = Environment.TickCount64;
        if (!detecting && nowMs >= nextDetect)
        {
            detecting = true;
            var known = detectedGame;
            bool fullPass = known == null || nowMs >= nextFullDetect;
            nextDetect = nowMs + GameDetector.PeriodMs(Hidden, PowerWatch.OnBattery, inGame) - 200;
            Task.Run(() =>
            {
                try
                {
                    if (!fullPass && GameDetector.StillRunning(known)) { AntiCheat.Observe(known.Name, known.Path); return; }
                    detectedGame = GameDetector.Find();
                    nextFullDetect = Environment.TickCount64 + GameDetector.FullPassInGameMs;
                }
                catch { }
                finally { detecting = false; }
            });
        }

        // Игра идёт: диски не опрашиваются, а на ноутбуке включается nvidia-smi.
        metrics.GameActive = recorder.IsRecording || detectedGame != null;

        bool wasRecording = recorder.IsRecording;
        string wasGame = recorder.CurrentGame;
        int wasPid = recorder.GamePid;
        int wasSession = recorder.SessionNo;
        recorder.Update(detectedGame, gpuOk ? gpu.Load : double.NaN);
        recorder.TrackResources(gpuOk ? gpu : null, total, avail);
        gtaLag.Update(recorder, metrics, gpuOk ? gpu : null, total, avail);
        if (page == PgOverview && expanded == HomeSection.Lag && !Hidden)
            LagPanel.Refresh(gtaLag, admin, settings.RecordFps);
        string nowGame = recorder.CurrentGame;
        int nowPid = recorder.GamePid;
        if (!wasRecording && recorder.IsRecording)
        {
            CheckMemoryAtGameStart();
            QueueHooks(() => GameHooks.RaiseStarted(nowGame, nowPid));
        }
        else if (wasRecording && recorder.IsRecording && wasGame == nowGame && wasSession == recorder.SessionNo && wasPid != nowPid)
        {
            // Та же сессия перешла на новый процесс игры (лаунчер → игра): службам — только новый номер процесса.
            // «Закончилась» и «началась» здесь означали бы второе уведомление о заряде, мигание второго монитора и т. п.
            QueueHooks(() => GameHooks.SwitchPid(nowPid));
        }
        else if (wasRecording && recorder.IsRecording && (wasGame != nowGame || wasPid != nowPid))
        {
            // Одна игра сменила другую за один такт (или игру перезапустили): службам — «закончилась» для прежней
            // (с ожиданием её обработчиков), затем «началась» для новой, иначе они держали бы номер процесса прежней игры.
            CheckMemoryAtGameStart();
            QueueHooks(() => { GameHooks.RaiseEnded(wait: true); GameHooks.RaiseStarted(nowGame, nowPid); });
        }
        if (wasRecording && !recorder.IsRecording) QueueHooks(() => GameHooks.RaiseEnded());
        UpdateLive();

        // Запросы к публичным узлам нужны только вкладке сети. У игры отдельный измеритель.
        net.Active = page == PgNet && !Hidden;

        // Сторож: первая проверка через минуту после запуска, дальше - раз в час смотрим, не прошли ли сутки.
        if (tick % 2400 == 40 && !watching && Watchdog.IsDue(settings)) RunWatchdog();
        if (tick % 2400 == 120) CheckWeeklyClean();

        var hottest = metrics.GpuSnapshot().Where(g => double.IsFinite(g.Temp)).MaxBy(g => g.Temp);
        alerts.Check(hottest?.Temp ?? double.NaN, avail, hottest?.Name);
        tray.SetTooltip(gpuOk
            ? L.F("GTATweaker · видеокарта {0} · свободно {1:0.0} ГБ", double.IsNaN(gpu.Temp) ? gpu.Load.ToString("0") + L.Pick(" %", "%") : $"{gpu.Temp:0} °C", avail)
            : L.F("GTATweaker · свободно {0:0.0} ГБ", avail));

        // Графики копят показания всегда, а двигаются только когда их видно.
        bool onOverview = page == PgOverview && expanded == HomeSection.Hardware && !Hidden;
        if (!Hidden) PushMeters();
        if (!double.IsNaN(load))
        {
            Chart.Push(load, gpuOk ? gpu.Load : double.NaN, onOverview && comp == Comp.Cpu);
        }

        if (tick % 2 == 1 && onOverview && comp == Comp.Ram) UpdateTopProcesses();
        if (tick % 2 == 1 && page == PgTweaks && !Hidden) RefreshRamProcesses();
        if (tick % 10 == 1 && !Hidden) UpdateDrives();
        // Диски опрашиваются раз в 6 часов; открыли список дисков — свежие сведения по запросу (не чаще раза в 2 минуты).
        bool diskView = onOverview && comp == Comp.Storage;
        if (diskView && !diskViewShown) metrics.RequestDiskRefresh();
        // Первый опрос дисков — через 5 минут после запуска; окно открыли раньше — «Обзору» нужны сведения сейчас.
        if (!Hidden && !metrics.DisksLoaded && tick % 20 == 1) metrics.RequestDiskRefresh();
        diskViewShown = diskView;
        UpdateOverview();
    }

    /// <summary>Обновить показатели на главной странице.</summary>
    private void UpdateOverview()
    {
        if (Hidden) return;
        if (total <= 0) (total, avail) = Metrics.ReadRam();

        if (page == PgOverview) UpdatePanelValues();

        if (!disksShown || tick % 20 == 0) UpdateDiskHealth();
    }

    /// <summary>
    /// Игра запустилась, а памяти мало: подсказка у часов, кто её занимает. Нажатие открывает «Оптимизацию»,
    /// где видно, что занимает ОЗУ, и можно освободить память.
    /// </summary>
    private void CheckMemoryAtGameStart()
    {
        if (!settings.AlertsEnabled || !settings.GetBool(AppSettings.LowRamAlertKey, true) || !Modules.On(settings, Modules.Memory) || avail <= 0 || avail >= 2.0) return;
        string game = recorder.CurrentGame;
        int pid = recorder.GamePid;
        double free = avail;
        Task.Run(() =>
        {
            var top = ProcessMemory.Top(3, pid);
            OnUi(() =>
            {
                string who = top.Count > 0 ? L.F(" Больше всего занимают: {0}.", ProcessMemory.Describe(top)) : "";
                tray.Notify(L.F("Мало памяти для {0}", game), L.F("Свободно {0:0.0} ГБ.{1} Нажмите, чтобы посмотреть список процессов.", free, who), true,
                    () => SelectTab(PgTweaks));
            });
        });
    }

    // ================================================================== сторож
    private void RunWatchdog()
    {
        watching = true;
        bool gaming = recorder.IsRecording;
        Task.Run(() =>
        {
            List<string> messages = null;
            try { messages = Watchdog.Run(settings, gaming); } catch { }
            OnUi(() =>
            {
                watching = false;
                UpdateWatchText();
                if (messages is { Count: > 0 } && settings.AlertsEnabled)
                {
                    string text = string.Join(" ", messages);
                    tray.Notify(L.T("Сторож: с прошлой проверки есть изменения"), text, true,
                        () => SelectTab(PgDiag));
                }
            });
        });
    }

    private void UpdateWatchText()
    {
        bool quiet = string.IsNullOrEmpty(settings.LastWatchSummary) || settings.LastWatchSummary == "изменений нет";
        WatchLast.Text = settings.LastWatch == DateTime.MinValue
            ? L.T("Первая проверка — через минуту после запуска.")
            : L.F("Последняя проверка {0}: {1}", settings.LastWatch.ToString(L.Pick("d MMMM, HH:mm", "MMMM d, HH:mm")), quiet ? L.T("изменений нет.") : L.T(settings.LastWatchSummary));
        WatchLast.Foreground = quiet ? Palette.Ink2 : Palette.Warn;
        WatchMark.Level = settings.LastWatch == DateTime.MinValue ? Severity.Info : quiet ? Severity.Ok : Severity.Warn;
    }

    // ================================================================== сеть
    private bool netChecksAttached;
    private string netAdapterShown;

    /// <summary>Проверки сети по кнопке (Panels\NetDiagPanel): подключаются при первом открытии вкладки, Wi‑Fi перечитывается каждый раз.</summary>
    private void ShowNetChecks()
    {
        if (panelHost == null) return;
        if (!netChecksAttached) { NetChecks.Attach(panelHost); netChecksAttached = true; }
        NetChecks.Shown();
    }

    private void UpdateNetPage()
    {
        if (page != PgNet || Hidden) return;
        DisplayNetwork();
    }

    private void DisplayNetwork()
    {
        var i = net.Internet.Stats();
        var r = net.Router.Stats();
        NetInetPing.Value = i.Last; NetInetAvg.Value = i.Avg; NetInetJitter.Value = i.Jitter; NetInetLoss.Value = i.LossPct;
        NetRouterPing.Value = r.Last; NetRouterAvg.Value = r.Avg; NetRouterJitter.Value = r.Jitter; NetRouterLoss.Value = r.LossPct;
        static Brush LossColor(double loss) => loss >= 2 ? Palette.Bad : loss > 0 ? Palette.Warn : Palette.Ink1;
        NetInetLoss.Foreground = LossColor(i.LossPct);
        NetRouterLoss.Foreground = LossColor(r.LossPct);
        NetInetChart.SetLive(net.Internet.Snapshot());
        NetRouterChart.SetLive(net.Router.Snapshot());
        NetRouterLabel.Title = net.Router.Host != null ? L.T("Роутер") + " · " + net.Router.Host : L.T("Роутер");
        // Подключение — чипами: тип, адаптер, скорость, роутер (NetMonitor пишет их через « · »).
        string adapter = net.AdapterText ?? "";
        if (!ReferenceEquals(adapter, netAdapterShown))
        {
            netAdapterShown = adapter;
            NetAdapterChips.ItemsSource = adapter.Split(" · ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        }
        string routerCap = net.Router.Host != null ? L.F("роутер {0}", net.Router.Host) : L.T("роутер");
        static string Ms(double v) => double.IsNaN(v) ? "" : (v < 10 ? v.ToString("0.0") : v.ToString("0")) + "\u202F" + L.Pick("мс", "ms");
        string routerVal = r.Count >= 3 ? (double.IsNaN(r.Avg) ? L.T("не отвечает") : Ms(r.Avg)) : "";
        string inetVal = i.Count >= 3 ? (double.IsNaN(i.Avg) ? L.T("нет ответа") : Ms(i.Avg)) : "";
        // Через VPN пинг до 1.1.1.1 часто не проходит — тогда задержка меряется DNS-запросом (NetMonitor.InternetByDns);
        // если 1.1.1.1 в сети закрыт совсем — до 8.8.8.8 или 77.88.8.8 (NetMonitor.InternetHosts).
        string inetHost = net.Internet.Host ?? NetMonitor.InternetHosts[0];
        NetInetLabel.Title = L.T("Интернет") + " · " + inetHost;
        string inetCap = L.T("интернет") + " · " + inetHost + (net.InternetByDns ? " · DNS" : ""), pcCap = L.T("этот компьютер");

        var result = NetworkAssessment.Evaluate(i, r);
        NetRoute.Set(routerVal, result.RouterHint, result.Router, inetVal, result.InternetHint, result.Internet, routerCap, inetCap, pcCap);
        string detail = result.Detail;

        if (net.Vpn)
            detail += " " + L.F("Подключение идёт через VPN «{0}»: задержка до интернета — это путь через сервер VPN, а роутер показан по обычному подключению.", net.VpnName);
        if (inetHost != NetMonitor.InternetHosts[0])
            detail += " " + L.F("1.1.1.1 в этой сети не отвечает, поэтому задержка до интернета меряется до {0} ({1})", inetHost, NetMonitor.HostOwner(inetHost))
                      + (net.InternetByDns ? L.T(" — DNS-запросом: пинг эта сеть не пропускает.") : ".");
        else if (net.InternetByDns)
            detail += " " + L.T("Пинг до интернета эта сеть не пропускает, поэтому задержка меряется DNS-запросом к тому же 1.1.1.1.");
        if (NetVerdict.Text != result.Title) Motion.SetText(NetVerdict, result.Title);
        NetVerdict.Foreground = result.Kind is PkKind.Warn or PkKind.Bad ? Palette.Warn : Palette.Ink1;
        NetDetail.Text = detail;
        NetPill.Text = result.Badge;
        NetPill.Kind = result.Kind;
    }

    // ================================================================== автозагрузка
    private void LoadStartup()
    {
        startup.Clear();
        foreach (var item in StartupManager.Load())
        {
            item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StartupItem.Enabled)) OnStartupToggled(item); };
            startup.Add(item);
        }
        startupLoaded = true;
        RegroupStartup();
        UpdateStartupCount();
        if (!admin) ShowStartupNote(L.T("Менять автозагрузку можно только с правами администратора — пока список только для просмотра."), warn: true);
    }

    /// <summary>Карточки по группам: запускаются, выключены, записи удалённых программ.</summary>
    private void RegroupStartup() => StartupList.ItemsSource = GTAOptimazer.Panels.StartupView.Group(startup);

    private void UpdateStartupCount()
    {
        int on = startup.Count(s => s.Enabled);
        StartupCells.SetStates(startup.Select(s => s.Enabled ? 1 : 0).OrderByDescending(x => x));
        StartupPill.Text = L.F("включено {0} из {1}", on, startup.Count);
        StartupPill.Kind = admin ? PkKind.Good : PkKind.Warn;
        StartupPill.Visibility = Visibility.Visible;
    }

    /// <summary>Последнее действие — строкой под счётом, с меткой: готово (зелёная точка) или внимание.</summary>
    private void ShowStartupNote(string text, bool warn)
    {
        StartupNoteRow.Visibility = Visibility.Visible;
        StartupNoteOk.Visibility = warn ? Visibility.Collapsed : Visibility.Visible;
        StartupNoteWarn.Visibility = warn ? Visibility.Visible : Visibility.Collapsed;
        Motion.SetText(StartupNote, text);
    }

    /// <summary>Переключатель действует сразу; если записать не удалось, он возвращается обратно.</summary>
    private void OnStartupToggled(StartupItem item)
    {
        try
        {
            item.Write?.Invoke(item.Enabled);
            ShowStartupNote(item.Enabled
                ? L.F("«{0}» снова запускается вместе с Windows.", item.Title)
                : L.F("«{0}» больше не запускается вместе с Windows. Саму программу это не удаляет.", item.Title), warn: false);
        }
        catch (Exception ex)
        {
            item.SetSilently(!item.Enabled);
            ShowStartupNote(L.F("Не удалось изменить «{0}»: {1}", item.Title, ex.Message), warn: true);
        }
        UpdateStartupCount();
        // Карточка переезжает в свою группу после того, как переключатель доиграл.
        Task.Delay(260).ContinueWith(_ => OnUi(RegroupStartup));
    }

    private static string ShortCpu(string name)
    {
        string s = HardwareInfo.ShortCpu(name);
        return s == "" ? L.T("процессор") : s;
    }

    /// <summary>Подставной список «Что занимает память» — только для служебных снимков окна (Panels.WindowShots).</summary>
    internal static List<(string Name, int Count, long Bytes)> ShotProcs;

    private bool topBusy;

    /// <summary>Самые тяжёлые процессы: перебор — в фоне, чтобы не задерживать окно.</summary>
    private async void UpdateTopProcesses()
    {
        if (topBusy) return;
        topBusy = true;
        try
        {
            int count = procs.Count;
            var top = ShotProcs ?? await Task.Run(() => TopProcesses(count));

            // Строки не пересоздаются, а обновляются на месте: список не мигает.
            for (int i = 0; i < procs.Count; i++)
            {
                if (i < top.Count) { procs[i].Name = top[i].Name; procs[i].Count = top[i].Count > 1 ? "×" + top[i].Count : ""; procs[i].Mem = Fmt.Size(top[i].Bytes); }
                else { procs[i].Name = ""; procs[i].Count = ""; procs[i].Mem = ""; }
            }
        }
        catch { }
        finally { topBusy = false; }
    }

    private static List<(string Name, int Count, long Bytes)> TopProcesses(int count)
    {
        var all = new Dictionary<string, (int Count, long Bytes)>();
        foreach (var p in ProcessSnapshot.Get())
        {
            all.TryGetValue(p.Name, out var v);
            all[p.Name] = (v.Count + 1, v.Bytes + p.Memory);
        }
        return all.OrderByDescending(x => x.Value.Bytes).Take(count).Select(x => (x.Key, x.Value.Count, x.Value.Bytes)).ToList();
    }

    private void UpdateDrives()
    {
        try
        {
            foreach (var d in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady))
            {
                string letter = d.Name.TrimEnd('\\');
                var vm = drives.FirstOrDefault(x => x.Letter == letter);
                if (vm == null) { vm = new DriveVm { Letter = letter }; drives.Add(vm); }
                long free = d.AvailableFreeSpace, total = d.TotalSize;
                vm.FreeText = L.F("{0} свободно", Fmt.Size(free));
                vm.Fraction = total > 0 ? 1 - (double)free / total : 0;
                vm.BarBrush = DiskSpace.Level(free, total) switch
                {
                    Severity.Bad => Palette.Bad,
                    Severity.Warn => Palette.Warn,
                    _ => Palette.Ink2
                };
            }
        }
        catch { }
    }

    private void UpdateDiskHealth()
    {
        if (!metrics.DisksLoaded) return;
        disksShown = true;
        var disks = metrics.Disks;
        if (disks.Count == 0)
        {
            DiskHealth.Text = L.T("Температуру и состояние дисков программа видит только с правами администратора.");
            DiskWarn.Visibility = Visibility.Collapsed;
            return;
        }

        static string Short(string n) => n.Replace("WDC ", "").Replace("Samsung SSD ", "").Split('-')[0].Trim();
        int healthy = disks.Count(d => d.Health == "Healthy");
        string head = healthy == disks.Count
            ? Fmt.Plural(disks.Count, "диск исправен", "диска исправны", "дисков исправны")
            : L.F("исправны {0} из {1} дисков", healthy, disks.Count);
        var temps = disks.Where(d => d.Temp != null).Select(d => $"{Short(d.Name)} {d.Temp:0} °C").ToList();
        DiskHealth.Text = temps.Count > 0 ? head + " · " + string.Join(" · ", temps) : head;

        var problems = disks.Where(d => d.Health != "Healthy" || d.ReadErrors > 0)
            .Select(d => d.Health != "Healthy"
                ? L.F("{0}: {1} — скопируйте важные данные", Short(d.Name), d.Health == "Unhealthy" ? L.T("Windows считает диск неисправным") : d.Health == "Warning" ? L.T("Windows предупреждает о проблемах с диском") : L.F("состояние «{0}»", d.Health))
                : L.F("{0}: ошибок чтения — {1:0}, наработка {2:N0} ч — не храните на нём важное", Short(d.Name), d.ReadErrors, d.Hours)).ToList();
        DiskWarn.Text = string.Join("\n", problems);
        DiskWarn.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ================================================================== диагностика
    private async void BtnDiag_Click(object sender, RoutedEventArgs e) => await RunDiagAsync();

    private bool diagRunning;

    private void AddDiag(DiagItem item, bool first = false)
    {
        if (item is DiagFinding f && !CanOpenPage(f.Link))
            f.Link = f.LinkText = "";
        var list = item.Level <= Severity.Warn ? diagAttention : item.Level == Severity.Info ? diagInfo : diagOk;
        if (first) list.Insert(0, item);
        else list.Add(item);
    }

    private async Task RunDiagAsync()
    {
        if (diagRunning) return;
        diagRunning = true;
        metrics.RequestDiskRefresh();       // сведения о дисках обновляются раз в 30 минут — к проверке освежить
        BtnDiag.IsEnabled = false;
        BtnDiag.Content = L.T("Проверяю…");
        BtnDiagSeen.IsEnabled = BtnDiagUnseen.IsEnabled = false;
        if (!diagRan) { DiagPill.Text = L.T("проверяю…"); DiagPill.Kind = PkKind.Accent; }
        BeginBusy();
        try
        {
            var items = await Task.Run(() => Diagnostics.Run(metrics, Tweaks.ReadItems(), settings));
            diagAttention.Clear(); diagInfo.Clear(); diagOk.Clear();
            foreach (var item in items) AddDiag(item);
            RecordHealth(items);
            diagRan = true;
            DiagPlaceholder.Visibility = Visibility.Collapsed;
            DiagScroll.ScrollToTop();

            bool marked = LogMarks.Any(settings);
            Motion.SetText(DiagNote, L.F("Проверены журналы Windows за {0} дней, диски, память, видеокарта и настройки.", Diagnostics.Days)
                                     + (marked ? L.T(" Просмотренные записи не учитываются — только новые.") : ""));
            UpdateDiagSeen(items);
            ShowDiagTally();
            DiagTime.Text = L.F("проверено в {0:HH:mm}", DateTime.Now);

            // Находки появляются по одной: читается как отдельные результаты, а не как стена текста.
            _ = Dispatcher.BeginInvoke(new Action(() => RevealRows(DiagAttention, DiagInfo, DiagOk)), DispatcherPriority.Loaded);
        }
        catch (Exception ex)
        {
            Motion.SetText(DiagNote, L.F("Проверка не удалась: {0}", ex.Message));
            if (!diagRan) { DiagPill.Text = L.T("результатов пока нет"); DiagPill.Kind = PkKind.Neutral; }
        }
        finally
        {
            EndBusy();
            BtnDiag.Content = L.T("Проверить снова");
            BtnDiag.IsEnabled = true;
            BtnDiagSeen.IsEnabled = BtnDiagUnseen.IsEnabled = true;
            diagRunning = false;
        }
    }

    /// <summary>Блок «Отметить как просмотренные»: есть что скрыть или есть отметки, которые можно снять.</summary>
    private void UpdateDiagSeen(IEnumerable<DiagItem> items)
    {
        bool canHide = items.OfType<DiagFinding>().Any(f => f.CanHide);
        var marks = LogMarks.Kinds.Keys.Select(k => LogMarks.Seen(k, settings)).Where(t => t != null).Select(t => t.Value).ToList();
        BtnDiagSeen.Visibility = canHide ? Visibility.Visible : Visibility.Collapsed;
        DiagUnseenRow.Visibility = marks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DiagSeenWhen.Text = marks.Count == 0 ? ""
            : L.F("Последняя отметка — {0}.", marks.Max().ToString(L.Pick("d MMMM, HH:mm", "MMMM d, HH:mm"), L.Culture));
        DiagSeenBlock.Visibility = canHide || marks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Отметить всё, что сейчас в списке из журналов, как просмотренное и проверить заново.</summary>
    private async void BtnDiagSeen_Click(object sender, RoutedEventArgs e)
    {
        var kinds = diagAttention.Concat(diagInfo).OfType<DiagFinding>().Where(f => f.CanHide).Select(f => f.Kind).Distinct().ToList();
        if (kinds.Count == 0) return;
        LogMarks.MarkSeen(kinds, settings);
        await RunDiagAsync();
    }

    /// <summary>«скрыть» у одной строки: отметить только её вид.</summary>
    private async void DiagHide_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DiagFinding f || !f.CanHide) return;
        LogMarks.MarkSeen(new[] { f.Kind }, settings);
        await RunDiagAsync();
    }

    private async void BtnDiagUnseen_Click(object sender, RoutedEventArgs e)
    {
        LogMarks.Reset(settings);
        await RunDiagAsync();
    }

    /// <summary>«Подробнее и что делать»: разбор записей журнала (только чтение).</summary>
    private void DiagDetails_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DiagFinding f || !f.HasDetails) return;
        new LogDetailsWindow(this, f.DetailsKind, f.Title, f.Level, metrics.Disks, settings).Show();
    }

    private void DiagLink_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DiagFinding f && f.HasLink) OpenTarget(f.Link);
    }

    private static void RevealRows(params ItemsControl[] lists)
    {
        int index = 0;
        foreach (var list in lists)
            foreach (var item in list.Items)
                if (list.ItemContainerGenerator.ContainerFromItem(item) is UIElement row)
                    Motion.Reveal(row, index++ * Motion.Stagger);
    }

    // ================================================================== очистка
    private bool cleanScanning;          // идёт подсчёт размеров
    private List<CleanupResult> cleanupResults;

    private void ResetCleanupReport()
    {
        cleanupResults = null;
        CleanupResults.ItemsSource = null;
        CleanupReport.Visibility = Visibility.Collapsed;
    }
    private Brush diskGain;

    private void UpdateCleanSelection()
    {
        UpdateCleanHead();
        CleanCategories.Note = scanned && !cleanScanning ? L.T("По размеру") : "";
        CleanCategories.Visibility = cleanShown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var ordered = cleanAll.Where(i => !i.SizeUnknown && i.Bytes > 0).OrderByDescending(i => i.Bytes).ToList();
        CleanSelection.Visibility = scanned && ordered.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        long sum = ordered.Where(i => i.Selected).Sum(i => i.Bytes);
        bool unknownSelected = cleanAll.Any(i => i.SizeUnknown && i.Selected);
        CleanHero.Text = sum == 0 ? "0 " + Fmt.MbUnit : Fmt.Size(sum);

        // Цвет и штриховка связывают размер в строке с участком полосы.
        for (int i = 0; i < ordered.Count; i++) ordered[i].Swatch = Panels.CInk.Pattern(i, ordered[i].Selected);
        CleanBar.SetParts(ordered.Select(i => ((double)i.Bytes, i.Swatch)));

        BtnClean.Content = sum > 0 ? L.F("Очистить {0}", Fmt.Size(sum)) : L.T("Очистить");
        BtnClean.IsEnabled = scanned && admin && busy == 0 && (sum > 0 || unknownSelected);
        UpdateDiskCard(sum);
    }

    /// <summary>Результат удаления считаем по выбранным категориям, отдельно от свободного места.</summary>
    private void UpdateCleanHead()
    {
        var shown = cleanAll.Where(i => !i.IsEmpty).ToList();
        long total = cleanAll.Where(i => !i.SizeUnknown && i.Bytes > 0).Sum(i => i.Bytes);
        string verdict; string pill = null; PkKind kind = PkKind.Accent;
        if (cleanScanning) verdict = L.T("Идёт поиск файлов");
        else if (!scanned) verdict = L.T("Поиск ещё не запускался");
        else if (cleanupResults != null)
        {
            verdict = CleanupResult.Heading(cleanupResults);
            pill = "Удалено " + Fmt.Size(cleanupResults.Sum(r => r.Bytes));
            kind = cleanupResults.All(r => r.Complete) ? PkKind.Good : PkKind.Warn;
        }
        else if (total > 0) { verdict = L.F("Всего найдено {0}", Fmt.Size(total)); pill = L.F("отмечено {0} из {1}", shown.Count(i => i.Selected), shown.Count); }
        else verdict = L.T("Мусора не найдено.").TrimEnd('.');
        if (CleanVerdict.Text != verdict) Motion.SetText(CleanVerdict, verdict);
        CleanPill.Visibility = pill == null ? Visibility.Collapsed : Visibility.Visible;
        if (pill != null) { CleanPill.Text = pill; CleanPill.Kind = kind; }
        CleanStatus.Text = !scanned || cleanScanning ? L.T("Сам поиск ничего не удаляет")
            : L.T("Удаление необратимо. Потребуется подтверждение.");
    }

    private static string SystemLetter()
    {
        try { return Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "C:"; } catch { return "C:"; }
    }

    /// <summary>Системный диск: свободно сейчас → после очистки отмеченного, шкала «свободно + что добавит очистка».</summary>
    private void UpdateDiskCard(long selected)
    {
        try
        {
            var disk = new DriveInfo(cleanDrive + @":\");
            DisplayDiskSpace(cleanDrive, disk.AvailableFreeSpace, disk.TotalSize, selected);
        }
        catch
        {
            DiskLabel.Title = L.F("Диск {0}:", cleanDrive);
            DiskNow.Text = "—";
            DiskAfterBox.Visibility = DiskArrow.Visibility = Visibility.Collapsed;
            DiskPlus.Text = "";
            DiskTick.Text = "Нет данных о свободном месте";
            DiskBar.SetParts([]);
        }
    }

    private void DisplayDiskSpace(string drive, double free, double size, long selected)
    {
        DiskLabel.Title = L.F(drive == Cleaner.SystemDrive ? "Системный диск {0} · {1}" : "Диск {0} · {1}",
            drive + ":", (size / Fmt.Gib).ToString("0", L.Culture) + " " + Fmt.GbUnit);
        DiskNow.Text = Fmt.Gb(free / Fmt.Gib);
        bool gain = selected > 0;
        DiskAfter.Text = Fmt.Gb((free + selected) / Fmt.Gib);
        DiskAfterBox.Visibility = DiskArrow.Visibility = gain ? Visibility.Visible : Visibility.Collapsed;
        diskGain ??= Panels.CInk.Gain();
        DiskBar.SetParts([(free, (Brush)FindResource("GroupBlue")), (selected, diskGain),
            (Math.Max(0, size - free - selected), (Brush)FindResource("Track"))]);
        DiskTick.Text = L.F("Свободно {0} % диска", Math.Round(100 * free / size).ToString("0", L.Culture));
        DiskPlus.Text = gain ? L.F("+{0} после очистки", Fmt.Size(selected)) : "";
    }

    /// <summary>После подсчёта: непустые категории по убыванию размера, пустые — отдельной группой внизу.</summary>
    private void ArrangeCleanLists()
    {
        cleanShown.Clear(); cleanEmpty.Clear();
        foreach (var item in cleanAll.Where(i => !i.IsEmpty).OrderBy(i => i.SizeUnknown ? 1 : 0).ThenByDescending(i => i.Bytes))
            cleanShown.Add(item);
        foreach (var item in cleanAll.Where(i => i.IsEmpty)) { item.Selected = false; cleanEmpty.Add(item); }
        CleanEmptyHdr.Title = L.F("ПУСТО ({0})", cleanEmpty.Count);
        CleanEmptyHdr.Visibility = cleanEmpty.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task ScanAllAsync()
    {
        foreach (var item in cleanAll) item.Pending = true;
        var items = cleanAll.ToList();
        // Сам список служит индикатором хода: карточки «проявляются» по мере того, как приходят размеры.
        await Task.Run(() =>
        {
            foreach (var item in items)
            {
                long size; try { size = item.Scan(); } catch { size = 0; }
                item.Bytes = size;
                item.Pending = false;
            }
        });
    }

    private async void BtnScan_Click(object sender, RoutedEventArgs e)
    {
        BtnScan.IsEnabled = false; BtnClean.IsEnabled = false;
        BeginBusy();
        try
        {
            // На время подсчёта возвращаем все категории в один список.
            cleanShown.Clear(); cleanEmpty.Clear();
            foreach (var item in cleanAll) cleanShown.Add(item);
            CleanEmptyHdr.Visibility = Visibility.Collapsed;
            CleanScroll.ScrollToTop();
            cleanScanning = true;
            ResetCleanupReport();
            UpdateCleanHead();
            Motion.SetText(CleanSummary, L.T("Считаю, сколько занимает каждая категория. Это может занять до минуты."));

            scanned = true;
            await ScanAllAsync();
            cleanScanning = false;
            ArrangeCleanLists();

            long total = cleanAll.Where(i => !i.SizeUnknown).Sum(i => Math.Max(0, i.Bytes));
            // Сколько найдено — в вердикте; здесь — что делать дальше.
            Motion.SetText(CleanSummary, !admin
                ? L.T("Удаление доступно только с правами администратора.")
                : total > 0 ? L.T("Отметьте, что хотите удалить. Отменить удаление нельзя.")
                : L.T("Мусора не найдено."));
            BtnScan.Style = (Style)FindResource("HomeAction");
            BtnScan.Content = L.T("Найти заново");
            BtnClean.Visibility = Visibility.Visible;
        }
        finally
        {
            cleanScanning = false;
            EndBusy();
            BtnScan.IsEnabled = true;
            UpdateCleanSelection();
        }
    }

    private async void BtnClean_Click(object sender, RoutedEventArgs e)
    {
        if (busy > 0 || !admin || !scanned) return;
        if (autoCleaning)
        {
            Motion.SetText(CleanSummary, "Идёт плановая очистка. После её завершения повторите поиск.");
            return;
        }
        var selected = cleanAll.Where(i => i.Selected && i.Bytes > 0).ToList();
        if (selected.Count == 0) return;
        string list = string.Join("\n", selected.Select(i => $"•  {i.TitleText}   ·   {Fmt.Size(i.Bytes)}"));
        var dialog = new Panels.GraphicsReview(this, null, $"Удалить около {Fmt.Size(selected.Sum(i => i.Bytes))}?",
            "Отменить удаление будет нельзя. Проверьте выбранные категории.\n\n" + list, "Удалить")
            { Title = "Очистка диска" };
        if (dialog.ShowDialog() != true || autoCleaning) return;

        BtnScan.IsEnabled = BtnClean.IsEnabled = CleanList.IsEnabled = false;
        BeginBusy();
        ResetCleanupReport();
        CleanScroll.ScrollToTop();
        var before = Cleaner.DriveFree(cleanDrive);
        var results = new List<CleanupResult>();
        try
        {
            foreach (var item in selected)
            {
                Motion.SetText(CleanSummary, $"Очищаем «{item.TitleText}»…");
                item.Pending = true;
                var result = await Task.Run(() => CleanupResult.Run(item));
                results.Add(result);
                if (result.Notice != null) ShowGameNotice(result.Notice);
                item.Selected = false;
            }
            var after = Cleaner.DriveFree(cleanDrive);
            await ScanAllAsync();
            ArrangeCleanLists();
            cleanupResults = results;
            CleanupResults.ItemsSource = results.Select(r => new
            {
                r.Title, r.Message, Color = r.Complete ? Palette.Ink1 : Palette.Warn
            }).ToArray();
            CleanupReport.Visibility = Visibility.Visible;
            Motion.SetText(CleanSummary, CleanupResult.SpaceChange(cleanDrive, before, after));
            BuildCleanDrives();
            UpdateDrives();
        }
        finally
        {
            EndBusy();
            BtnScan.IsEnabled = CleanList.IsEnabled = true;
            UpdateCleanSelection();
        }
    }

    // ================================================================== оптимизация
    private List<RamAppRow> ramApps = new();
    private bool ramRefreshing;
    private bool ramFreeing;
    private string ramResult;

    private sealed class RamAppRow(string name) : Notifier
    {
        private bool selected;
        private long bytes;
        private string count = "";
        private int index;

        public string Name { get; } = name;
        public string Title { get; } = ProcessMemory.Pretty(name);
        public string Count => count;
        public long Bytes => bytes;
        public string Mem => Fmt.Size(bytes);
        public Brush Swatch => !Selected ? Panels.CInk.B("LineStrong") : (index % 4) switch
        {
            0 => Panels.CInk.B("Accent"),
            1 => Panels.CInk.Mix("Accent", "Track", 0.35),
            2 => Panels.CInk.Mix("Accent", "Track", 0.62),
            _ => Panels.CInk.Mix("Accent", "Track", 0.78),
        };

        public bool Selected
        {
            get => selected;
            set { if (Set(ref selected, value)) Raise(nameof(Swatch)); }
        }

        public void Update(int position, int processes, long workingSet)
        {
            if (Set(ref bytes, workingSet, nameof(Bytes))) Raise(nameof(Mem));
            Set(ref count, processes > 1 ? $"×{processes}" : "", nameof(Count));
            if (index == position) return;
            index = position;
            Raise(nameof(Swatch));
        }
    }

    private int RamGamePid => recorder.IsRecording ? recorder.GamePid : detectedGame?.Pid ?? 0;

    private async void RefreshRamProcesses()
    {
        if (ramRefreshing || ramFreeing) return;
        ramRefreshing = true;
        try
        {
            int gamePid = RamGamePid;
            var top = ShotProcs ?? await Task.Run(() => MemoryBoost.TrimCandidates(settings, gamePid)
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Name: g.Key, Count: g.Count(), Bytes: g.Sum(p => p.WorkingSet)))
                .OrderByDescending(p => p.Bytes).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList());
            if (ramFreeing) return;

            var existing = ramApps.ToDictionary(app => app.Name, StringComparer.OrdinalIgnoreCase);
            var rows = new List<RamAppRow>(top.Count);
            for (int i = 0; i < top.Count; i++)
            {
                var app = top[i];
                if (!existing.TryGetValue(app.Name, out var row))
                {
                    row = new RamAppRow(app.Name);
                    row.PropertyChanged += (_, e) =>
                    {
                        if (e.PropertyName == nameof(RamAppRow.Selected)) { ramResult = null; UpdateRamSelection(); }
                    };
                }
                row.Update(i, app.Count, app.Bytes);
                rows.Add(row);
            }
            if (!ramApps.SequenceEqual(rows))
            {
                ramApps = rows;
                RamProcesses.ItemsSource = rows;
            }
            RamProcessesEmpty.Text = L.T("Нет фоновых приложений для очистки.");
            RamProcessesEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateRamSelection();
        }
        catch (Exception ex)
        {
            Log.Error("список процессов по ОЗУ", ex);
            if (RamProcesses.Items.Count == 0)
                RamProcessesEmpty.Text = L.T("Не удалось получить список процессов.");
        }
        finally { ramRefreshing = false; }
    }

    private void UpdateRamSelection()
    {
        var selected = ramApps.Where(app => app.Selected).ToList();
        double selectedGb = selected.Sum(app => app.Bytes) / Fmt.Gib;
        RamSelected.Value = selectedGb;
        RamSelectedTitle.Text = selected.Count == 0 ? "ОЗУ выбранных приложений" : $"Выбрано приложений · {selected.Count}";
        ClearRam.Visibility = selected.Count > 0 && !ramFreeing ? Visibility.Visible : Visibility.Collapsed;
        BtnFreeRam.IsEnabled = admin && !ramFreeing && selected.Count > 0;
        RamProcesses.IsEnabled = !ramFreeing;
        RamStatus.Text = ramFreeing ? L.T("Освобождаю ОЗУ…") : ramResult
            ?? (!admin ? L.T("Для освобождения ОЗУ нужны права администратора.")
                : selected.Count == 0 ? L.T("Отметьте приложения для очистки.") : "");

        var (totalGb, availableGb) = Metrics.ReadRam();
        if (totalGb <= 0) return;
        double usedGb = Math.Max(0, totalGb - availableGb);
        double scale = selectedGb > usedGb ? usedGb / selectedGb : 1;
        var parts = new List<(double, Brush)> { (Math.Max(0, usedGb - selectedGb), Panels.CInk.B("LineStrong")) };
        parts.AddRange(selected.Select(app => (app.Bytes / Fmt.Gib * scale, app.Swatch)));
        parts.Add((availableGb, Brushes.Transparent));
        RamBar.SetParts(parts);
        RamNote.Text = L.F("Занято {0} из {1}", MemoryBoost.Gb(usedGb), MemoryBoost.Gb(totalGb));
    }

    private void ClearRam_Click(object sender, RoutedEventArgs e)
    {
        foreach (var app in ramApps) app.Selected = false;
    }

    private async void BtnFreeRam_Click(object sender, RoutedEventArgs e)
    {
        if (!admin || ramFreeing) return;
        var selected = ramApps.Where(app => app.Selected).Select(app => app.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (selected.Count == 0) return;

        int gamePid = RamGamePid;
        ramFreeing = true;
        UpdateRamSelection();
        BeginBusy();
        try
        {
            var result = await Task.Run(() =>
            {
                var boost = MemoryBoost.BoostSelected(settings, gamePid, selected);
                MemoryBoost.Remember(settings, boost);
                return boost;
            });
            ramResult = MemoryBoost.Describe(result);
        }
        catch (Exception ex)
        {
            Log.Error("освобождение ОЗУ", ex);
            ramResult = L.F("Не удалось освободить ОЗУ: {0}", ex.Message);
        }
        finally
        {
            ramFreeing = false;
            UpdateRamSelection();
            EndBusy();
            if (page == PgTweaks) RefreshRamProcesses();
        }
    }
}
