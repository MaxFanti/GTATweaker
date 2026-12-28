using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GTAOptimazer.Panels;
using GTAOptimazer.Services;

namespace GTAOptimazer;

/// <summary>Каталог настроек и переключение между страницами одной группы.</summary>
public partial class MainWindow
{
    public sealed record SystemGroup(string Name, string ColorKey, string IconKey)
    {
        public Brush Color => (Brush)Application.Current.FindResource(ColorKey);
        public Geometry Icon => (Geometry)Application.Current.FindResource(IconKey);
    }

    public sealed class SystemSection
    {
        public SystemGroup Group { get; init; }
        // Title остаётся постоянным ключом для ссылок sys: и настроек модулей.
        public string Title { get; init; }
        public string TitleText => L.T(Title);
        public string Label { get; init; }
        public string Hint { get; init; }
        public string IconKey { get; init; }
        public Geometry Icon => (Geometry)Application.Current.FindResource(IconKey);
        public string Keywords => $"{TitleText} {Label} {Hint} {Group.Name}";
        public bool Matches(string[] words) => words.All(word => Keywords.Contains(word, StringComparison.CurrentCultureIgnoreCase));
        public Func<FrameworkElement> Create { get; init; }
        public Action Shown { get; init; }
        public FrameworkElement View;
    }

    private SystemSection currentSystem;
    private List<SystemSection> filteredSections = new();
    private Button lastSystemButton;
    private readonly List<SystemSection> sections = new();
    private PanelHost panelHost;
    private volatile LiveData live = new();

    private void InitSystem()
    {
        // Отметки «просмотрено» общие для «Диагностики», осмотра, раздела «Сбои драйвера» и сторожа — в одних настройках.
        LogMarks.Settings = settings;

        panelHost = new PanelHost
        {
            Admin = admin,
            Settings = settings,
            BeginBusy = () => OnUi(BeginBusy),
            EndBusy = () => OnUi(EndBusy),
            Notify = (title, text, warning, click) => OnUi(() => { if (settings.AlertsEnabled) tray.Notify(title, text, warning, click); }),
            DetectedGame = () => detectedGame?.Name,
            ShowGameNotice = ShowGameNotice,
            Live = () => live,
            Sessions = () => sessions,
            InstalledGames = () => installedGames,
            Hardware = () => hw,
            GameFeed = () => recorder.LiveFeed(),
            Ui = OnUi,
            Open = target => OnUi(() => OpenTarget(target)),
        };

        StartupHolder.Children.Remove(StartupBody);
        sections.AddRange(SystemSections.Build(
            () => { tray.Autostart.Attach(StartupSelf); return StartupBody; },
            () => { tray.Autostart.Refresh(); if (!startupLoaded) LoadStartup(); })
            .Where(s => !Modules.SectionHidden(settings, s.Title)));
        BindSystemCatalog();

        // Службы разделов: подписка на начало и конец игры, возврат временных изменений после сбоя.
        SystemSections.InitServices(panelHost);
    }

    private void BindSystemCatalog()
    {
        RamLinks.ItemsSource = sections.Where(s => s.Title is "Память в игре" or "Автозагрузка").ToList();
        RamLinksCard.Visibility = RamLinks.HasItems ? Visibility.Visible : Visibility.Collapsed;
        FilterSystem();
    }

    /// <summary>Снимок показаний для разделов и панели на телефоне (вызывается на каждом такте).</summary>
    private void UpdateLive()
    {
        var (ping, _, _, _, count) = net.Internet.Stats();
        live = new LiveData
        {
            Recording = recorder.IsRecording,
            Game = recorder.IsRecording ? recorder.CurrentGame ?? "" : "",
            SessionSeconds = recorder.IsRecording ? (DateTime.Now - recorder.StartedAt).TotalSeconds : 0,
            Fps = recorder.IsRecording ? recorder.LiveFps : double.NaN,
            CpuLoad = load,
            CpuGhz = ghz,
            GpuLoad = gpuOk ? gpu.Load : double.NaN,
            GpuTemp = gpuOk ? gpu.Temp : double.NaN,
            GpuFanPct = gpuOk ? gpu.Fan : double.NaN,
            GpuFanRpm = gpuOk ? gpu.FanRpm : double.NaN,
            GpuPowerW = gpuOk ? gpu.Power : double.NaN,
            VramUsedGb = gpuOk && !double.IsNaN(gpu.MemUsed) ? gpu.MemUsed / 1024 : double.NaN,
            RamFreeGb = total > 0 ? avail : double.NaN,
            RamTotalGb = total > 0 ? total : double.NaN,
            PingMs = net.Active && count > 0 ? ping : double.NaN,
            GpuName = hw?.MainGpu?.Name ?? "",
        };
    }

    private void OpenSystem()
    {
        if (currentSystem == null) return;
        (currentSystem.View as ISystemPanel)?.Shown();
        currentSystem.Shown?.Invoke();
    }

    private void CatalogScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Два ряда карточек с заголовками и отступами по 93 px, снизу 17 px.
        const int frame = 2 * 93 + 17;
        CatalogScroll.Tag = Math.Clamp(Math.Floor((e.NewSize.Height - frame) / 8), 30, 65);
    }

    private void FilterSystem()
    {
        string[] words = SystemQuery.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        filteredSections = sections.Where(s => s.Matches(words)).ToList();
        SystemGroups.ItemsSource = filteredSections.GroupBy(s => s.Group)
            .Select(g => new { Group = g.Key, Items = g.ToList() }).ToList();
        SystemEmpty.Visibility = filteredSections.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SystemPlaceholder.Visibility = SystemQuery.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SystemClear.Visibility = SystemQuery.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CatalogScroll.ScrollToTop();
    }

    private void SystemQuery_Changed(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) FilterSystem();
    }

    private void SystemQuery_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && filteredSections.Count > 0)
        {
            ShowSystemSection(filteredSections[0].Title);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            SystemQuery.Clear();
            SystemTab.Focus();
            e.Handled = true;
        }
    }

    private void ClearSystemQuery_Click(object sender, RoutedEventArgs e)
    {
        SystemQuery.Clear();
        SystemQuery.Focus();
    }

    private void SystemEntry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SystemSection s } b) return;
        ShowSystemSection(s.Title);
        lastSystemButton = b;
    }

    private void SystemCatalog_Click(object sender, RoutedEventArgs e) => ShowSystemCatalog();

    private void ShowSystemCatalog()
    {
        currentSystem = null;
        SysHost.Content = null;
        SystemDetails.Visibility = Visibility.Collapsed;
        SystemCatalog.Visibility = Visibility.Visible;
        if (lastSystemButton?.IsVisible == true) lastSystemButton.Focus();
        lastSystemButton = null;
    }

    // Одинаковая карта для показа кнопок и самого перехода. Отдельные страницы обзора
    // используют общую вкладку, но открываются на нужном экране.
    private static (int Page, HomeSection Home) TabDestination(string name) => name switch
    {
        "Мониторинг" or "Мой компьютер" => (PgOverview, HomeSection.Hardware),
        "Почему лагает GTA?" or "Фризы и FPS" => (PgOverview, HomeSection.Lag),
        "Графика GTA V" or "Графика" => (PgOverview, HomeSection.Graphics),
        "Обзор" or "Главная" or "GTA V" => (PgOverview, HomeSection.Summary),
        "Соцсети" => (PgSocial, default),
        "Сеть" => (PgNet, default),
        "Диагностика" => (PgDiag, default),
        "Очистка" => (PgClean, default),
        "Оптимизация" => (PgTweaks, default),
        "Система" => (PgSystem, default),
        _ => (-1, default),
    };

    internal bool CanOpenPage(string link) => CanOpenPage(link, sections);

    internal static bool CanOpenPage(string link, IReadOnlyList<SystemSection> available)
    {
        if (string.IsNullOrEmpty(link) || link.Length <= 4) return false;
        string name = link[4..];
        return link[..4] switch
        {
            "tab:" => TabDestination(name).Page >= 0,
            "sys:" => available.Any(s => s.Title == name),
            _ => false,
        };
    }

    /// <summary>Переход для служебных снимков окна (Panels.WindowShots).</summary>
    internal void ShotTarget(string target) => OpenTarget(target);

    internal void OpenTarget(string target)
    {
        if (string.IsNullOrEmpty(target)) return;
        int colon = target.IndexOf(':');
        string kind = colon < 0 ? target : target[..colon], name = colon < 0 ? "" : target[(colon + 1)..];
        switch (kind)
        {
            case "sys": ShowSystemSection(name); break;
            case "clean": OpenCleanFor(name); break;
            // «comp:Cpu» (Gpu, Ram, Storage, Board) — подробный вид детали на «Обзоре».
            case "comp" when Enum.TryParse(name, out Comp c): OpenComp(c); break;
            case "theme": ShowThemePicker(); break;
            case "scroll" when double.TryParse(name, out double off): SysScroll.ScrollToVerticalOffset(off); break;
            case "tab":
                var (index, home) = TabDestination(name);
                if (index == PgOverview) ShowHome(home);
                else if (index >= 0)
                {
                    if (index == PgSystem) ShowSystemCatalog();
                    if (index == PgNet) NetLiveChoice.IsChecked = true;
                    SelectTab(index);
                }
                break;
        }
    }

    /// <summary>Переход к конкретной настройке из каталога или диагностики.</summary>
    private void ShowSystemSection(string title)
    {
        var s = sections.FirstOrDefault(x => x.Title == title);
        if (s == null) return;
        lastSystemButton = null;
        if (page != PgSystem)
        {
            currentSystem = null;
            SelectTab(PgSystem);
        }
        if (currentSystem?.Group != s.Group)
            SystemPeers.ItemsSource = sections.Where(x => x.Group == s.Group).ToList();
        SystemCatalog.Visibility = Visibility.Collapsed;
        SystemDetails.Visibility = Visibility.Visible;
        if (SystemPeers.SelectedItem == s) DisplaySystemSection(s);
        else SystemPeers.SelectedItem = s;
        SystemPeers.Focus();
    }

    private void SystemPeers_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SystemPeers.SelectedItem is SystemSection s) DisplaySystemSection(s);
    }

    private void DisplaySystemSection(SystemSection s)
    {
        currentSystem = s;
        if (s.View == null)
        {
            try
            {
                s.View = s.Create();
                (s.View as ISystemPanel)?.Attach(panelHost);
            }
            catch (Exception ex)
            {
                s.View = new TextBlock { Text = L.F("Не удалось открыть раздел: {0}", ex.Message), Style = (Style)FindResource("Body") };
            }
        }
        SysHost.Content = s.View;
        SysScroll.ScrollToTop();
        OpenSystem();
        Motion.Reveal(SysHost, 0, 6);
    }
}

/// <summary>Состав вкладки «Система». Новые разделы добавляются сюда.</summary>
public static class SystemSections
{
    private static readonly MainWindow.SystemGroup Game = new("Для игры", "GroupPink", "IcoGamepad");
    private static readonly MainWindow.SystemGroup Graphics = new("Экран и графика", "GroupBlue", "IcoDisplay");
    private static readonly MainWindow.SystemGroup Devices = new("Устройства", "GroupLilac", "IcoKeyboard");
    private static readonly MainWindow.SystemGroup Windows = new("Windows", "GroupMint", "IcoCores");

    public static List<MainWindow.SystemSection> Build(Func<FrameworkElement> startup, Action showStartup) =>
    [
        Section(Game, "Питание", "Схемы и производительность", "IcoBolt", () => new PowerPanel()),
        Section(Game, "Память в игре", "Свободная ОЗУ", "IcoRam", () => new MemoryPanel()),
        Section(Game, "Сценарии", "Действия при запуске игры", "IcoScenario", () => new ScenariosPanel()),
        Section(Game, "Обновления Windows", "Пауза на время игры", "IcoSync", () => new UpdatesPanel(), "Обновления"),

        Section(Graphics, "Монитор", "Разрешение и частота", "IcoDisplay", () => new DisplayPanel()),
        Section(Graphics, GpuVendors.SectionTitle(GpuVendors.MainVendor), "Профили для игр", "IcoGpu",
            () => new NvidiaPanel(), GpuVendors.MainVendor == "NVIDIA" ? "Настройки NVIDIA" : "Видеокарта"),
        Section(Graphics, "Вентиляторы", "Охлаждение видеокарты", "IcoFan", () => new FansPanel()),
        Section(Graphics, "Сбои драйвера", "Журнал ошибок GPU", "IcoFailure", () => new GpuDriverPanel()),

        Section(Devices, "Клавиатура и мышь", "Клавиши и частота опроса", "IcoKeyboard", () => new InputPanel()),
        Section(Devices, "Звук", "Вывод звука и микрофон", "IcoAudio", () => new SoundPanel()),
        Section(Devices, "Драйверы", "Проверка версий", "IcoDriver", () => new DriversPanel()),
        Section(Devices, "Проверка дисков", "Ошибки файловой системы", "IcoDrive", () => new DisksPanel()),

        Section(Windows, "Автозагрузка", "Запуск вместе с Windows", "IcoStartup", startup, shown: showStartup),
        Section(Windows, "Оформление", "Анимации и эффекты", "IcoWindow", () => new VisualPanel()),
        Section(Windows, "Файл подкачки", "Виртуальная память", "IcoLayers", () => new PagefilePanel()),
        Section(Windows, "Установленные программы", "Поиск и удаление", "IcoOverview", () => new ProgramsPanel(), "Программы"),
    ];

    private static MainWindow.SystemSection Section(MainWindow.SystemGroup group, string title, string hint,
        string icon, Func<FrameworkElement> create, string label = null, Action shown = null) => new()
    {
        Group = group, Title = title, Label = label ?? title, Hint = hint, IconKey = icon, Create = create, Shown = shown,
    };

    internal static IReadOnlyList<string> Services { get; } =
    [
        "PowerAuto", "UpdateGuard", "MemoryBoost", "DisplayCheck", "InputTuning", "AudioDevices", "GpuDriver", "NvidiaProfiles", "FanControl",
        "VisualFx", "Pagefile", "VersionCheck",
        // Версия 1.5: службы подключаются по имени, отсутствующая просто пропускается.
        "HardwareChecks", "StabilityChecks", "LaptopCheck", "ProgramsList", "GameFinder", "HealthScore", "NetDiag",
        "GameScenario",
    ];

    public static void InitServices(PanelHost host)
    {
        foreach (var name in Services)
        {
            if (Modules.ServiceSkipped(host.Settings, name)) { Log.Info("модуль выключен, служба не запускается: " + name); continue; }
            try
            {
                var type = typeof(SystemSections).Assembly.GetType("GTAOptimazer.Services." + name);
                type?.GetMethod("Init", new[] { typeof(PanelHost) })?.Invoke(null, new object[] { host });
            }
            catch (Exception ex) { Log.Error("запуск службы " + name, ex.GetBaseException()); }
        }
    }
}
