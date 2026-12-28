using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GTAOptimazer.Services;

namespace GTAOptimazer;

/// <summary>Комплектующие, которые можно открыть на главной странице.</summary>
public enum Comp { Cpu, Gpu, Ram, Storage, Board }

/// <summary>Строка показаний в правой панели: пиктограмма, подпись, значение.</summary>
public class ReadingVm : Notifier
{
    public Geometry Icon { get; set; }
    public string Label { get; set; }
    private string value = "—";
    public string Value { get => value; set => Set(ref this.value, value); }
    private Brush ink = Palette.Ink1;
    public Brush Ink { get => ink; set => Set(ref ink, value); }
}

/// <summary>Пункт списка «Компоненты».</summary>
public class CompVm : Notifier
{
    public Comp Comp { get; set; }
    private Brush surface = Brushes.Transparent;
    public Brush Surface { get => surface; set => Set(ref surface, value); }
    public Geometry Icon { get; set; }
    public string Title { get; set; }
    private string model = "—", value = "";
    public string Model { get => model; set => Set(ref model, value); }
    public string Value { get => value; set => Set(ref this.value, value); }
    public GpuSample Card { get; set; }
    public UsageTrace Trace { get; init; }
    private string percent = "—";
    public string Percent { get => percent; set => Set(ref percent, value); }
}

public partial class MainWindow
{
    private Comp? comp;
    private HardwareInfo hw = new();
    private readonly ObservableCollection<ReadingVm> readings = new();
    private readonly List<CompVm> compItems = new();
    private List<CompVm> gpuRows = new();
    private string selectedGpu;

    private static Geometry GetIcon(string key) => (Geometry)Application.Current.FindResource(key);

    private static string CompTitle(Comp c) => c switch
    {
        Comp.Cpu => L.T("Процессор"), Comp.Gpu => L.T("Видеокарта"), Comp.Ram => L.T("Память"), Comp.Storage => L.T("Диски"), _ => L.T("Материнская плата"),
    };

    private static string CompIcon(Comp c) => c switch
    {
        Comp.Cpu => "IcoCpu", Comp.Gpu => "IcoGpu", Comp.Ram => "IcoRam", Comp.Storage => "IcoDrive", _ => "IcoBoard",
    };


    private void InitComponents()
    {
        foreach (Comp c in new[] { Comp.Cpu, Comp.Ram, Comp.Storage, Comp.Board })
            compItems.Add(new CompVm { Comp = c, Icon = GetIcon(CompIcon(c)), Title = CompTitle(c) });
        HardwareSummary.DataContext = compItems;
        CompRows.ItemsSource = readings;
        UpdateGpuRows([new GpuSample()]);
    }

    private void InitOverview()
    {
        InitComponents();

        // Паспорт железа читается один раз в фоне.
        // Запуск в трей (автозапуск при входе в Windows): чтение отложено до 25 с, пока окно не откроют, — не спорит с запуском Windows и игр.
        Task.Run(async () =>
        {
            for (int i = 0; i < 50 && heavyDeferred; i++) await Task.Delay(500);
            // SMBIOS остаётся доступен, даже если опрос через CIM не сработал.
            var bios = VersionCheck.ReadBios();
            OnUi(() =>
            {
                hw.Board = bios.Board;
                hw.BoardMaker = bios.BoardMaker;
                hw.Bios = bios.Version;
                if (!Hidden) UpdatePanelValues();
            });
            var info = HardwareInfo.Query();
            if (info.Board == "") info.Board = bios.Board;
            if (info.BoardMaker == "") info.BoardMaker = bios.BoardMaker;
            if (info.Bios == "") info.Bios = bios.Version;
            PixelDigits.RamMts = info.Ram.Select(m => m.Mhz).DefaultIfEmpty(0).Max();
            OnUi(() =>
            {
                hw = info;
                metrics.GpuInventory = info.Gpus;
                metrics.FallbackGpuName = info.MainGpu?.Name ?? "";
                metrics.FallbackGpuDriver = info.MainGpu?.Driver ?? "";
                metrics.FallbackVramGb = info.MainGpu?.VramGb ?? 0;
                GameTuning.IsNvidia = info.MainGpu == null || info.MainGpu.Vendor == "NVIDIA";
                GameTuning.GpuName = info.MainGpu?.Name ?? "";
                if (!Hidden) UpdatePanelValues();
            });
        });
    }

    private void Hardware_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        OpenComp((Comp)button.Tag, (button.DataContext as CompVm)?.Card?.Id);
    }

    private void UpdateGpuRows(List<GpuSample> cards)
    {
        if (cards.Count == 0) cards.Add(new GpuSample());
        if (!gpuRows.Select(row => row.Card.Id).SequenceEqual(cards.Select(card => card.Id)))
        {
            int previous = gpuRows.FindIndex(row => row.Card.Id == selectedGpu);
            gpuRows = cards.Select((card, i) => new CompVm
            {
                Comp = Comp.Gpu, Card = card, Icon = GetIcon("IcoGpu"),
                Title = cards.Count == 1 ? CompTitle(Comp.Gpu) : $"Видеокарта {i + 1}",
                Trace = new UsageTrace { LineColor = Color.FromRgb(121, 174, 255) }
            }).ToList();
            GpuRows.ItemsSource = gpuRows;
            CompList.ItemsSource = compItems.Take(1).Concat(gpuRows).Concat(compItems.Skip(1)).ToList();
            if (comp == Comp.Gpu && !cards.Any(g => g.Id == selectedGpu))
                selectedGpu = cards[previous >= 0 && previous < cards.Count ? previous : 0].Id;
            if (StatusRows.Children.OfType<Button>().FirstOrDefault()?.Height is double height && double.IsFinite(height))
                FitHardwareRows(height);
        }
        for (int i = 0; i < cards.Count; i++)
        {
            var row = gpuRows[i];
            var card = row.Card = cards[i];
            row.Model = card.Name == "" ? "—" : HardwareInfo.ShortGpu(card.Name);
            row.Percent = double.IsFinite(card.Load) ? $"{card.Load:0}%" : "—";
            row.Value = double.IsFinite(card.Temp) ? $"{card.Temp:0} °C  ·  {row.Percent}" : row.Percent;
            row.Surface = comp == Comp.Gpu && card.Id == selectedGpu ? (Brush)FindResource("RedTint") : Brushes.Transparent;
        }
        FactGpu.Text = string.Join("\n", gpuRows.Select(row => row.Model));
        FactVram.Text = string.Join("\n", cards.Select(g => g.MemTotal > 0 ? $"{g.MemTotal / 1024:0.#} ГБ" : "—"));
        FactDriver.Text = string.Join("\n", cards.Select(g => g.Driver == "" ? "—" : g.Driver));
    }

    private void ShowDetails(Comp? component)
    {
        comp = component;
        PanelBody.Visibility = comp.HasValue ? Visibility.Visible : Visibility.Collapsed;
        HealthBlock.Visibility = comp.HasValue ? Visibility.Collapsed : Visibility.Visible;
        ToHealth.Visibility = comp.HasValue ? Visibility.Visible : Visibility.Collapsed;
        foreach (var item in compItems.Concat(gpuRows))
            item.Surface = item.Comp == comp && (item.Card == null || item.Card.Id == selectedGpu)
                ? (Brush)FindResource("RedTint") : Brushes.Transparent;
        PanelScroll.ScrollToTop();
    }

    private void BtnBack_Click(object sender, RoutedEventArgs e) => GoBack();

    private void GoBack()
    {
        if (comp.HasValue) ShowDetails(null);
        else BackToSummary();
    }

    // Esc, Backspace, Alt+← и кнопка мыши «назад» возвращают к общему виду.
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (UpdateMenu.Visibility == Visibility.Visible && e.Key == Key.Escape)
        {
            CloseUpdateMenu();
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && !ActionsPopup.IsOpen)
        {
            if (e.Key == Key.F && page == PgSystem && SystemQuery.IsVisible)
            {
                SystemQuery.Focus();
                SystemQuery.SelectAll();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F && FilterQuery.IsVisible && FilterQuery.IsEnabled)
            {
                FilterQuery.Focus();
                FilterQuery.SelectAll();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter && !e.IsRepeat && GraphicsEditor.Pending > 0 && e.OriginalSource is not TextBox)
            {
                e.Handled = true;
                GraphicsEditor.ReviewDraft();
                return;
            }
        }
        if (ActionsPopup.IsOpen && e.Key == Key.Escape) { ActionsPopup.IsOpen = false; e.Handled = true; return; }
        if (e.Key == Key.Escape && FilterQuery.IsKeyboardFocused) { FilterQuery.Clear(); GraphicsTab.Focus(); e.Handled = true; return; }
        bool back = e.Key is Key.Escape or Key.Back || (e.Key == Key.System && e.SystemKey == Key.Left);
        if (back && page == PgNet && NetChecksChoice.IsChecked == true)
        {
            NetLiveChoice.IsChecked = true;
            NetLiveChoice.Focus();
            e.Handled = true;
            return;
        }
        if (back && page == PgSystem && currentSystem != null &&
            e.OriginalSource is not TextBox && Keyboard.FocusedElement is not ComboBox { IsDropDownOpen: true })
        {
            ShowSystemCatalog();
            e.Handled = true;
            return;
        }
        if (back && page == PgOverview && expanded != HomeSection.Summary && e.OriginalSource is not TextBox
            && !GraphicsEditor.ScreenMenuOpen) { GoBack(); e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (!UpdateMenu.IsMouseOver && !VersionButton.IsMouseOver && UpdateMenu.Visibility == Visibility.Visible)
            CloseUpdateMenu();
        if (e.ChangedButton == MouseButton.XButton1 && page == PgSystem && currentSystem != null)
        {
            ShowSystemCatalog();
            e.Handled = true;
            return;
        }
        if (e.ChangedButton == MouseButton.XButton1 && page == PgOverview && expanded != HomeSection.Summary) { GoBack(); e.Handled = true; }
        base.OnPreviewMouseDown(e);
    }

    private void OpenComp(Comp c, string gpuId = null)
    {
        if (page != PgOverview || expanded != HomeSection.Hardware) ShowHome(HomeSection.Hardware);
        if (c == Comp.Gpu) selectedGpu = gpuId ?? gpuRows.FirstOrDefault(row => row.Card.Id == gpu.Id)?.Card.Id ?? gpuRows[0].Card.Id;
        ShowDetails(c);
        if (c == Comp.Ram) UpdateTopProcesses();
        CompGlyph.Data = GetIcon(CompIcon(c));
        CompName.Text = CompTitle(c);
        readings.Clear();
        void Row(string icon, string label) => readings.Add(new ReadingVm { Icon = GetIcon(icon), Label = label });
        switch (c)
        {
            case Comp.Gpu:
                Row("IcoCores", L.T("Загрузка")); Row("IcoBolt", L.T("Потребление")); Row("IcoWave", L.T("Частота")); Row("IcoFan", L.T("Вентилятор")); Row("IcoRam", L.T("Видеопамять")); Row("IcoInfo", L.T("Драйвер"));
                break;
            case Comp.Cpu:
                Row("IcoWave", L.T("Частота сейчас")); Row("IcoCores", L.T("Ядра / потоки")); Row("IcoClock", L.T("Базовая частота")); Row("IcoCpu", L.T("Сокет")); Row("IcoTemp", L.T("Температура"));
                break;
            case Comp.Ram:
                Row("IcoRam", L.T("Доступно программам")); Row("IcoCores", L.T("Планки")); Row("IcoWave", L.T("Частота"));
                break;
            case Comp.Storage:
                Row("IcoDrive", L.T("Свободно на системном")); Row("IcoShield", L.T("Состояние")); Row("IcoTemp", L.T("Температура"));
                break;
            case Comp.Board:
                Row("IcoBoard", L.T("Производитель")); Row("IcoCpu", L.T("Чипсет")); Row("IcoInfo", "BIOS"); Row("IcoClock", L.T("Без перезагрузки"));
                break;
        }
        CompHero.Visibility = c == Comp.Board ? Visibility.Collapsed : Visibility.Visible;
        BlockChart.Visibility = c == Comp.Cpu ? Visibility.Visible : Visibility.Collapsed;
        BlockProcs.Visibility = c == Comp.Ram ? Visibility.Visible : Visibility.Collapsed;
        BlockDisks.Visibility = c == Comp.Storage ? Visibility.Visible : Visibility.Collapsed;
        CompHero.Value = double.NaN;
        UpdatePanelValues();
    }

    // Проценты по-английски пишутся слитно («93%»), остальные единицы и русский — через пробел.
    private static string Num(double v, string format, string unit) => double.IsNaN(v) ? "—" : v.ToString(format) + (unit.Length == 0 ? "" : unit == "%" && L.En ? unit : " " + unit);

    private void UpdatePanelValues()
    {
        string gpuName = GpuShortName();
        double vram = gpuOk && gpu.MemTotal > 0 ? gpu.MemTotal / 1024d : hw.MainGpu?.VramGb ?? 0;
        UpdateGpuRows(metrics.GpuSnapshot());
        int build = Environment.OSVersion.Version.Build;
        FactCpu.Text = Fmt.Plural(Environment.ProcessorCount, "поток", "потока", "потоков");
        FactOs.Text = $"Windows {(build >= 22000 ? 11 : 10)} · {build}";
        GraphicsEditor.UpdateAdapter(gpuName);
        GraphicsEditor.UpdateGpuMemory(gpuOk ? gpu.MemUsed : double.NaN, vram * 1024);
        var drive = SystemDrive();
        static string LoadText(double usage, double temp) => double.IsFinite(temp) ? $"{temp:0} °C  ·  {Num(usage, "0", "%")}" : Num(usage, "0", "%");
        foreach (var item in compItems)
        {
            var (model, reading) = item.Comp switch
            {
                Comp.Cpu => (HardwareInfo.ShortCpu(metrics.CpuName ?? ""), LoadText(load, Afterburner.CpuTempC())),
                Comp.Ram => (total > 0 ? $"{total - avail:0.0} из {total:0.#} ГБ  {hw.RamType}" : "", Num(total > 0 ? 100 * (1 - avail / total) : double.NaN, "0", "%")),
                Comp.Storage => (drive == null ? "" : $"Свободно на {drive.Name[..2]}", drive == null ? "" : Fmt.Size(drive.AvailableFreeSpace)),
                _ => (hw.Board.Split('(')[0].Trim(), "")
            };
            item.Model = string.IsNullOrWhiteSpace(model) ? "—" : model;
            item.Value = reading;
        }
        if (comp is not Comp c) return;
        double used = total - avail;
        switch (c)
        {
            case Comp.Gpu:
                var selected = gpuRows.FirstOrDefault(row => row.Card.Id == selectedGpu) ?? gpuRows[0];
                var card = selected.Card;
                CompName.Text = selected.Title;
                CompModel.Text = card.Name != "" ? card.Name : L.T("Видеокарта не определена");
                SetRow(5, card.Driver.Length > 0 ? card.Driver : "—");
                // Температуру отдают драйвер NVIDIA и Windows (у отдельных видеокарт AMD и Intel); без неё главное число — загрузка.
                bool hasTemp = double.IsFinite(card.Temp);
                CompHero.Unit = hasTemp ? "°C" : "%"; CompHero.Format = "0";
                CompHero.Value = hasTemp ? card.Temp : card.Load;
                CompHero.Foreground = hasTemp && card.Temp >= 83 ? Palette.Warn : Palette.Ink1;
                SetRow(0, Num(card.Load, "0", "%"));
                SetRow(1, card.PowerText);
                SetRow(2, Num(card.Clock, "0", L.Pick("МГц", "MHz")));
                SetRow(3, card.FanText);
                string capacity = card.MemTotal > 0 ? $"{card.MemTotal / 1024:0.#} {Fmt.GbUnit}" : "—";
                SetRow(4, double.IsFinite(card.MemUsed) ? $"{card.MemUsed / 1024:0.0} / {capacity}" : capacity);
                break;
            case Comp.Cpu:
                CompModel.Text = string.IsNullOrEmpty(metrics.CpuName) ? L.T("Процессор") : HardwareInfo.ShortCpu(metrics.CpuName);
                CompHero.Unit = "%"; CompHero.Format = "0";
                CompHero.Value = load;
                CompHero.Foreground = Palette.Ink1;
                SetRow(0, Num(ghz, "0.00", L.Pick("ГГц", "GHz")));
                SetRow(1, hw.Cores > 0 ? $"{hw.Cores} / {hw.Threads}" : "—");
                SetRow(2, hw.MaxMhz > 0 ? $"{hw.MaxMhz / 1000.0:0.0} {L.Pick("ГГц", "GHz")}" : "—");
                SetRow(3, CpuSocket());
                // Температура — из MSI Afterburner или HWiNFO, если запущен один из них (своего драйвера у программы нет).
                double cpuTemp = Afterburner.CpuTempC();
                if (!double.IsNaN(cpuTemp))
                {
                    SetRow(4, $"{cpuTemp:0} °C", cpuTemp >= 85 ? Palette.Warn : null);
                    CompNote.Text = L.F("Температуру процессора передаёт {0}.", Afterburner.CpuSource);
                }
                else
                {
                    bool hwi = Afterburner.CpuSource == "HWiNFO";
                    // Не прочерк, а откуда взять (бот 09.12: «добавьте температуру процессора» — человек не видел пояснения под строками).
                    SetRow(4, Afterburner.Lost ? L.F("{0} закрыт", hwi ? "HWiNFO" : "Afterburner") : L.T("нужен Afterburner"), Afterburner.Lost ? Palette.Warn : Palette.Ink3);
                    CompNote.Text = !Afterburner.Lost
                        ? L.T("Температуру процессора Windows не сообщает без стороннего драйвера. Запустите бесплатный MSI Afterburner (работает на любых ПК, не только MSI) или HWiNFO с включённой «Shared Memory Support» — и она появится здесь.")
                        : hwi ? L.T("Температура пропала: HWiNFO закрыт или выключил общую память (в бесплатной версии — через 12 часов). Включите в его настройках «Shared Memory Support» — и она вернётся здесь.")
                        : L.T("Температура пропала: MSI Afterburner закрыт. Запустите его снова — и она вернётся здесь.");
                }
                break;
            case Comp.Ram:
                // Планки из таблицы платы — только если сходятся с тем, что видит Windows (в виртуальной машине там 1 × 1 ГБ при 4 ГБ).
                CompModel.Text = hw.Ram.Count > 0 && MemoryProfile.SticksMatch(hw.Ram.Sum(m => m.SizeGb), total) ? $"{hw.Ram.Count} × {hw.Ram[0].SizeGb:0} {Fmt.GbUnit}  ·  {hw.Ram[0].Maker} {hw.RamType}".TrimEnd() : $"{Math.Round(total):0} {Fmt.GbUnit}";
                CompHero.Unit = $"/ {total:0.0} {Fmt.GbUnit}"; CompHero.Format = "0.0";
                CompHero.Value = used;
                CompHero.Foreground = avail < 2 ? Palette.Warn : Palette.Ink1;
                SetRow(0, $"{avail:0.0} {Fmt.GbUnit}", avail < 2 ? Palette.Warn : null);
                SetRow(1, hw.Ram.Count > 0 ? string.Join(" + ", hw.Ram.Select(m => $"{m.SizeGb:0}")) + " " + Fmt.GbUnit : "—");
                SetRow(2, hw.Ram.Count > 0 && hw.Ram[0].Mhz > 0 ? $"{hw.Ram[0].Mhz} {L.Pick("МТ/с", "MT/s")}" : "—");
                break;
            case Comp.Storage:
            {
                var sys = drive;
                var sysDisk = SystemPhysDisk();
                CompModel.Text = metrics.Disks.Count > 0
                    ? L.F("{0}  ·  системный {1}", Fmt.Plural(metrics.Disks.Count, "диск", "диска", "дисков"), ShortDisk(sysDisk.Name))
                    : Fmt.Plural(drives.Count, "раздел", "раздела", "разделов");
                CompHero.Unit = L.T("ГБ своб."); CompHero.Format = "0";
                long free = sys?.AvailableFreeSpace ?? 0, total = sys?.TotalSize ?? 0;
                CompHero.Value = total > 0 ? free / Fmt.Gib : double.NaN;
                CompHero.Foreground = DiskSpace.Level(free, total) is Severity.Bad or Severity.Warn ? Palette.Warn : Palette.Ink1;
                SetRow(0, total <= 0 ? "—" : L.F("{0:0} %  из {1}", 100.0 * free / total, Fmt.Size(total)));
                var disks = metrics.Disks;
                // То же правило, что в «Диагностике» (PhysDisk.Bad): ошибки чтения и износ — тоже не «исправен».
                int bad = disks.Count(d => d.Bad), known = disks.Count(d => d.HealthKnown || d.Bad);
                SetRow(1, disks.Count == 0 ? (metrics.DisksLoaded ? L.T("нужны права администратора") : L.T("читаю…"))
                    : bad > 0 ? L.F("исправны {0} из {1}", disks.Count - bad, disks.Count)
                    : known == disks.Count ? L.T("все исправны") : L.T("неисправностей не видно"), bad > 0 ? Palette.Bad : null);
                var temps = disks.Where(d => d.Temp != null).Select(d => d.Temp.Value).ToList();
                SetRow(2, temps.Count > 0 ? L.F("до {0:0} °C", temps.Max()) : "—");
                break;
            }
            case Comp.Board:
                CompModel.Text = hw.Board != "" ? hw.Board : L.T("Модель не определена");
                SetRow(0, hw.MakerShort != "" ? hw.MakerShort : "—");
                SetRow(1, hw.Chipset != "" ? hw.Chipset : "—");
                SetRow(2, hw.Bios != "" ? hw.Bios + (hw.BiosDate.Length > 0 ? L.F(" от {0}", hw.BiosDate) : "") : "—");
                var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
                SetRow(3, Fmt.Duration(up));
                break;
        }
        CompNote.Visibility = c == Comp.Cpu ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetRow(int i, string value, Brush ink = null)
    {
        if (i >= readings.Count) return;
        readings[i].Value = value;
        readings[i].Ink = ink ?? Palette.Ink1;
    }

    private string CpuSocket() => hw.SocketName != "" ? hw.SocketName : "—";

    /// <summary>Полное имя главной видеокарты: от драйвера NVIDIA, иначе из паспорта (AMD, Intel).</summary>
    private string GpuFullName() => gpuOk && !string.IsNullOrEmpty(gpu.Name) ? gpu.Name : hw.MainGpu?.Name ?? "";

    private string GpuShortName() => HardwareInfo.ShortGpu(GpuFullName());

    /// <summary>Физический диск, на котором стоит Windows (по паспорту), иначе первый.</summary>
    private PhysDisk SystemPhysDisk() =>
        metrics.Disks.FirstOrDefault(d => hw.SystemDisk != "" && d.Name.Equals(hw.SystemDisk, StringComparison.OrdinalIgnoreCase)) ?? metrics.Disks.FirstOrDefault();

    private static DriveInfo SystemDrive()
    {
        try { var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)); return d.IsReady ? d : null; } catch { return null; }
    }

    private static string ShortDisk(string n) => n.Replace("WDC ", "").Replace("Samsung SSD ", "Samsung ").Split('-')[0].Trim();
}
