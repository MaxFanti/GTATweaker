using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GTAOptimazer.Services;
using Option = GTAOptimazer.Services.GtaProfile.Option;

namespace GTAOptimazer.Panels;

public partial class GtaEditor : UserControl
{
    private GtaProfile profile;
    internal GtaTarget Target { get; private set; }
    internal Action<bool, GtaProfile> Change { get; set; }
    internal Action<GtaTargetPicker, Window> ConnectPicker { get; set; }
    internal event Action StateChanged;
    internal bool Ready => profile != null;
    internal int Selection => selected;
    internal int SavedSelection { get; private set; }
    internal int Pending => profile?.Changes.Count() ?? 0;
    internal bool ScreenMenuOpen => optionRows.Values.Any(row => row.Input is ComboBox { IsDropDownOpen: true });
    internal string ProblemMessage => Problem.Text;
    private DateTime loadedAt;
    private int selected;
    private double vramCapacityMb;
    private double? estimatedVramMb;
    private readonly Dictionary<Option,int> custom = new();
    private readonly Dictionary<Option,Action> refresh = new();
    private readonly Dictionary<Option, (FrameworkElement Input, ComparisonSlot Preview)> optionRows = new();
    private GtaComparison comparison;
    private Option previewOption;
    private string baselineFps = "";
    internal string BaselineFps
    {
        get => comparison?.BaselineFps ?? baselineFps;
        set
        {
            baselineFps = value;
            if (comparison != null) comparison.BaselineFps = value;
        }
    }
    private Brush muted => (Brush)FindResource("Ink3");
    private Brush tile => (Brush)FindResource("Track");
    private Brush Accent => (Brush)FindResource("Accent");
    internal static readonly string[] Tips = [
        "Стандартные текстуры и тени. FXAA, MSAA, SSAO и тесселяция выключены.",
        "Стандартные текстуры, высокие шейдеры и отражения. FXAA включено, MSAA выключено.",
        "Высокие текстуры и тени. Если FPS проседает, сравните с выключенным MSAA.",
        "Больше деталей и MSAA ×4. Проверьте запас видеопамяти в игре.",
        "Меняйте по одному параметру и сравнивайте FPS на одном маршруте."
    ];

    internal string SavedSummary => string.Join("   ·   ", new[] { GtaProfile.Titles[SavedSelection], profile.SavedResolution ?? profile.ResolutionForEstimate,
        $"VRAM ≈ {profile.EstimateVramMb(saved: true) / 1024:0.00} ГБ" }.Where(p => !string.IsNullOrEmpty(p)));

    internal bool HasBackup { get; private set; }
    internal string MemoryWarning => vramCapacityMb > 0 && estimatedVramMb > vramCapacityMb
        ? $"\nПо оценке игре потребуется {estimatedVramMb / 1024:0.00} ГБ при объёме видеопамяти {vramCapacityMb / 1024:0.##} ГБ. Возможны фризы."
        : "";
    internal string ProfileTip => Tips[selected];
    internal string ProfileSummary => string.Join("  ·  ", new[]
    {
        GtaProfile.Titles[selected], profile?.Resolution, profile?.SelectedAspect,
        estimatedVramMb is double mb ? $"≈ {mb / 1024:0.00} ГБ" : null
    }.Where(part => !string.IsNullOrEmpty(part)));

    public GtaEditor()
    {
        InitializeComponent();
        Profiles.Selected += Choose;
    }

    internal void UpdateAdapter(string name)
    {
        AdapterTitle.Text = string.IsNullOrWhiteSpace(name) ? "Графика" : name;
        AdapterTitle.ToolTip = AdapterTitle.Text;
    }

    // Подсказка остаётся в поле зрения, пока слева прокручиваются параметры.
    private void ScrollChanged(object sender, ScrollChangedEventArgs e) => PositionSidebar();
    private void ColumnSizeChanged(object sender, SizeChangedEventArgs e) => PositionSidebar();

    private void PositionSidebar()
    {
        if (Columns == null || Sidebar == null || Scroll.ViewportHeight < Sidebar.ActualHeight + 20)
        {
            if (SideOffset != null) SideOffset.Y = 0;
            return;
        }
        double top = Columns.TranslatePoint(new Point(), Scroll).Y;
        SideOffset.Y = Math.Clamp(14 - top, 0, Math.Max(0, Columns.ActualHeight - Sidebar.ActualHeight));
    }

    internal void UpdateGpuMemory(double usedMb, double totalMb)
    {
        CurrentVram.Text = double.IsFinite(usedMb) && usedMb >= 0
            ? $"Все приложения сейчас · {usedMb / 1024:0.0} ГБ" : "Все приложения сейчас · —";
        double capacity = double.IsFinite(totalMb) && totalMb > 0 ? totalMb : 0;
        if (capacity == vramCapacityMb) return;
        vramCapacityMb = capacity;
        UpdateVramMeter();
    }

    private void UpdateVramMeter()
    {
        string capacity = vramCapacityMb > 0 ? $" / {vramCapacityMb / 1024:0.##}" : "";
        EstimatedVram.Text = estimatedVramMb is double estimate ? $"≈ {estimate / 1024:0.00}{capacity} ГБ" : "—";
        double ratio = vramCapacityMb > 0 ? estimatedVramMb.GetValueOrDefault() / vramCapacityMb : 0;
        FillBar.ScaleX = Math.Min(1, ratio);
        var color = (Brush)FindResource(ratio > 1 ? "Warn" : "PrimaryFill");
        VramBar.Background = color;
        EstimatedVram.Foreground = ratio > 1 ? color : Foreground;
        CapacityWarning.Visibility = ratio > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void LoadTarget(GtaTarget target)
    {
        SetPreview(null);
        if (target != Target) baselineFps = "";
        Target = target;
        UnavailablePath.Text = target.FileName;
        GamePicker.Update(target);
        RecoveryPicker.Update(target);
        Refresh(force: true);
    }

    internal void Refresh(bool force = false)
    {
        if (Target == null) return;
        string path = Target.FileName;
        bool hadBackup = HasBackup;
        HasBackup = File.Exists(GtaProfile.Backup(path));
        Restore.Visibility = EmergencyRestore.Visibility = HasBackup ? Visibility.Visible : Visibility.Collapsed;
        if (!force && hadBackup != HasBackup) StateChanged?.Invoke();
        // Не теряем черновик при переключении вкладок или закрытии диалога.
        if (!force && Pending > 0) return;
        try
        {
            if (!File.Exists(path))
                throw new IOException($"Запустите {Target.Title} и закройте игру, чтобы она создала файл настроек.");
            var modified = File.GetLastWriteTimeUtc(path);
            if (!force && profile != null && loadedAt == modified) return;
            var data = new GtaProfile(path, DisplayCheck.GameResolutions());
            SetPreview(null);
            if (profile == null || !profile.SameFileContents(data)) baselineFps = "";
            loadedAt = modified;
            profile = data;
            custom.Clear();
            Scroll.Visibility = Visibility.Visible;
            Unavailable.Visibility = Visibility.Collapsed;
            Scroll.ScrollToTop();
            SavedSelection = data.MatchingPreset;
            Choose(SavedSelection);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidDataException)
        {
            ShowUnavailable(ex);
        }
    }

    private void ShowUnavailable(Exception ex)
    {
        profile = null;
        custom.Clear();
        SetPreview(null);
        estimatedVramMb = null;
        UpdateVramMeter();
        Problem.Text = ex switch
        {
            System.Xml.XmlException => $"В settings.xml есть ошибки. Проверьте файл или запустите {Target.Title}, чтобы обновить его.",
            UnauthorizedAccessException => "Нет доступа к settings.xml. Проверьте права на чтение файла.",
            _ => ex.Message
        };
        Scroll.Visibility = Visibility.Collapsed;
        Unavailable.Visibility = Visibility.Visible;
        StateChanged?.Invoke();
    }

    private void Retry(object sender, RoutedEventArgs e) => Refresh(true);

    internal void Choose(int index)
    {
        if (!Ready) return;
        selected = index;
        // Start manual editing from the active preset, or return to the last manual draft.
        if (index != 4) profile.Select(index);
        if (index == 4)
            foreach (var (o,v) in custom) profile.Draft[o] = v;
        SetPreview(null);
        hintOption = null;
        Rows.Children.Clear();
        refresh.Clear();
        optionRows.Clear();
        var notices = new List<string>();
        if (profile.GraphicsCount < GtaProfile.Options.Length)
            notices.Add($"В файле доступно {profile.GraphicsCount} из {GtaProfile.Options.Length} параметров графики.");
        if (profile.Resolution == null) notices.Add("Разрешение не распознано. Для расчёта принято 1920×1080.");
        if (!profile.Draft.ContainsKey(GtaProfile.AspectRatio)) notices.Add("Формат экрана не распознан.");
        ParameterStatus.Text = string.Join(" ", notices);
        ParameterStatus.Visibility = notices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var group in profile.Draft.Keys.GroupBy(o => o.Group))
        {
            var groupRows = new StackPanel { Tag = group.Key, Margin = new Thickness(0, 0, 0, 18) };
            groupRows.Children.Add(new TextBlock
            {
                Text = group.Key, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 4, 0, 9)
            });
            Rows.Children.Add(groupRows);
            foreach (var o in group) AddRow(groupRows, o);
        }
        Filter(groupIndex, query);
        UpdateSummary();
    }

    private static readonly string[] Groups = [GtaProfile.ScreenGroup, .. GtaProfile.Options.Select(o => o.Group).Distinct()];
    private int groupIndex;
    private bool ChangesOnly => groupIndex == Groups.Length + 1;
    private string query = "";

    internal void Filter(int index, string text)
    {
        groupIndex = index;
        query = text;
        if (!Ready) return;
        ApplyFilter();
        ShowHint(null);
        Scroll.ScrollToTop();
    }

    private void ApplyFilter()
    {
        string target = groupIndex == 0 || ChangesOnly ? null : Groups[groupIndex - 1];
        bool any = false;
        foreach (var group in Rows.Children.OfType<StackPanel>())
        {
            bool visible = false;
            foreach (var item in group.Children.OfType<Border>())
            {
                var o = (Option)item.Tag;
                string aliases = o == profile.ResolutionOption ? "ScreenWidth ScreenHeight разрешение экрана" :
                    o == GtaProfile.AspectRatio ? "формат " + string.Join(" ", o.Names) : "";
                bool match = (!ChangesOnly || profile.Draft[o] != profile.Original[o]) && (target == null || o.Group == target) &&
                    (query.Length == 0 || $"{o.Label} {o.Key} {o.Group} {aliases}".Contains(query, StringComparison.OrdinalIgnoreCase));
                item.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                visible |= match;
            }
            group.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            any |= visible;
        }
        EmptyFilter.Text = ChangesOnly ? "Здесь появятся параметры, которые отличаются от значений в файле."
            : query.Length == 0 ? "В файле нет параметров этой группы." : "Настройка не найдена. Попробуйте другое название.";
        EmptyFilter.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Edit(Option option, int value, bool revert = false)
    {
        profile.Draft[option] = value;
        if (option.Key == "MSAA" && !GtaProfile.SupportsTxaa(value))
            foreach (var o in profile.Draft.Keys.Where(o => o.Key == "TXAA_Enabled")) profile.Draft[o] = 0;
        // Параметры экрана не входят в пресет. Смена формата или разрешения
        // сама по себе не должна переводить «Баланс» в «Свой вариант».
        if (Pending == 0) selected = SavedSelection;
        else if (!option.Screen) selected = profile.Changes.All(o => o.Screen) ? SavedSelection : 4;
        if (!option.Screen)
        {
            custom.Clear();
            if (selected == 4 && Pending > 0)
                foreach (var (o,v) in profile.Draft)
                    if (!o.Screen) custom[o] = v;
        }
        hintOption = revert ? null : option;
        SetPreview(revert || option.Screen ? null : option, animate: true);
        UpdateSummary();
    }

    private void SetPreview(Option option, bool animate = false)
    {
        if (previewOption == option)
        {
            comparison?.Update(profile, option);
            return;
        }

        if (comparison != null)
        {
            baselineFps = comparison.BaselineFps;
            comparison.HideRequested -= ClosePreview;
            optionRows[previewOption].Preview.Close(animate);
        }

        previewOption = option;
        comparison = null;
        if (option == null) return;

        comparison = new GtaComparison { BaselineFps = baselineFps };
        comparison.Update(profile, option);
        comparison.HideRequested += ClosePreview;
        optionRows[option].Preview.Open(comparison, animate);
    }

    private void ClosePreview()
    {
        if (previewOption == null) return;
        var input = optionRows[previewOption].Input;
        SetPreview(null, animate: true);
        if (!input.IsVisible || (!input.Focus() && !input.MoveFocus(new TraversalRequest(FocusNavigationDirection.First))))
            Profiles.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    private static string Description(string key) => key switch
    {
        "Resolution" => "Чем больше пикселей в кадре, тем больше памяти нужно для буферов и сглаживания. Разрешение Windows останется прежним.",
        "AspectRatio" => "«Авто» берёт пропорции из разрешения. Другой формат может растянуть кадр. Расход VRAM при этом не меняется.",
        "FXAA_Enabled" => "Смягчает края объектов с небольшой нагрузкой на видеокарту.",
        "MSAA" => "Убирает ступеньки на контурах. Чем выше значение, тем больше нагрузка.",
        "TXAA_Enabled" => "Уменьшает мерцание в движении. Нужны MSAA ×2 или ×4 и совместимая карта NVIDIA.",
        "ReflectionMSAA" => "Сглаживает края объектов в отражениях.",
        "GrassQuality" => "Влияет на густоту травы. Попробуйте снизить, если FPS падает за городом.",
        "ShadowQuality" => "Определяет чёткость теней от зданий, машин и персонажей.",
        "TextureQuality" => "Чёткие поверхности требуют больше видеопамяти.",
        "AnisotropicFiltering" => "Делает текстуры чётче вдали и под острым углом к камере.",
        "WaterQuality" => "Влияет на рябь, прозрачность и отражения на воде.",
        "Shadow_SoftShadows" => "Смягчает края теней. Для минимальной нагрузки выберите резкие тени.",
        "SSAO" => "Затемняет углы и участки, где поверхности соприкасаются.",
        "Tessellation" => "Добавляет рельеф стволам деревьев и другим объектам.",
        "PostFX" => "Влияет на свечение и блики. Глубина резкости и размытие в движении работают с уровня «Очень высокое».",
        "ShaderQuality" => "Влияет на освещение и то, как выглядят материалы.",
        "ReflectionQuality" => "Меняет детализацию отражений на автомобилях, стёклах и воде.",
        "ParticleQuality" => "Влияет на дым, искры и другие эффекты.",
        "DoF" => "Размывает фон за объектом в фокусе.",
        "MotionBlurStrength" => "Снизьте до нуля, чтобы убрать размытие при движении камеры.",
        "LodScale" => "Чем выше значение, тем дальше видны детализированные объекты.",
        "MaxLodScale" => "Добавляет детали вдали. Может снизить FPS в городе.",
        "UltraShadows_Enabled" => "Делает края теней чётче и увеличивает расход видеопамяти.",
        "Shadow_LongShadows" => "Добавляет вытянутые тени на рассвете и закате.",
        "HdStreamingInFlight" => "Загружает больше деталей при полётах над картой.",
        _ => ""
    };

    private Option hintOption;
    private void ShowHint(Option option)
    {
        if (!Ready) return;
        hintOption = option;
        bool screen = option == null && groupIndex == 1;
        HintTitle.Text = option?.Label ?? (screen ? GtaProfile.ScreenGroup : GtaProfile.Titles[selected]);
        Hint.Text = option != null ? Description(option.Key) : screen
            ? "Выберите разрешение, которое монитор поддерживает при текущей частоте. Профили сохранят ваш выбор."
            : ProfileTip;
        Facts.Children.Clear();
        if (option != null)
        {
            AddFact("В файле", option.Display(profile.Original[option]));
            AddFact("Выбрано", option.Display(profile.Draft[option]));
        }
        else if (screen)
        {
            foreach (var o in profile.Draft.Keys.Where(o => o.Screen))
                AddFact(o.Label, o.Display(profile.Draft[o]));
        }
        else
        {
            foreach (var key in new[] { "MSAA", "TextureQuality", "ShadowQuality", "LodScale", "GrassQuality" })
            {
                var o = profile.Draft.Keys.FirstOrDefault(x => x.Key == key);
                if (o != null) AddFact(o.Label, o.Display(profile.Draft[o]));
            }
        }

        void AddFact(string label, string value)
        {
            var line = new DockPanel { Margin = new Thickness(0, 4, 0, 1) };
            var readout = new TextBlock { Text = value, FontWeight = FontWeights.SemiBold };
            DockPanel.SetDock(readout, Dock.Right);
            line.Children.Add(readout);
            line.Children.Add(new TextBlock { Text = label, Foreground = muted, TextTrimming = TextTrimming.CharacterEllipsis });
            Facts.Children.Add(line);
        }
    }

    private void AddRow(Panel groupRows, Option o)
    {
        var row = new DockPanel { MinHeight = 48, Margin = new Thickness(13, 0, 9, 0) };
        var label = new TextBlock { Text = o.Label, FontSize = 15.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
        var dot = new System.Windows.Shapes.Ellipse { Fill = Accent, Width = 7, Height = 7, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var caption = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 10, 4) };
        DockPanel.SetDock(dot, Dock.Right);
        caption.Children.Add(dot);
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(label);
        var original = new TextBlock { Foreground = muted, FontSize = 12.5, Margin = new Thickness(0, 1, 0, 0),
            Text = "В файле · " + o.Display(profile.Original[o]) };
        name.Children.Add(original);
        caption.Children.Add(name);
        var undo = new Button
        {
            Content = "↶", FontSize = 19, Width = 32, Height = 32, Margin = new Thickness(0, 0, 10, 0),
            Background = Brushes.Transparent, Foreground = muted, ToolTip = "Вернуть значение из файла"
        };
        System.Windows.Automation.AutomationProperties.SetName(undo, o.Label + ", вернуть значение из файла");
        undo.Click += (_, _) => Edit(o, profile.Original[o], revert: true);
        int Value() => profile.Draft[o];
        FrameworkElement input;
        Action sync;
        bool RequiresMsaa() => o.Key == "TXAA_Enabled" && !profile.Draft.Any(p => p.Key.Key == "MSAA" && GtaProfile.SupportsTxaa(p.Value));
        if (o.Screen)
        {
            ComboLook.Ensure();
            var list = new ComboBox
            {
                Style = TryFindResource("KeyList") as Style, Width = 226, Height = 36,
                ItemsSource = o == profile.ResolutionOption ? profile.ResolutionChoices : o.Names,
                SelectedIndex = Value(), VerticalAlignment = VerticalAlignment.Center
            };
            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedIndex >= 0 && list.SelectedIndex != Value()) Edit(o, list.SelectedIndex);
            };
            sync = () => list.SelectedIndex = Value();
            input = list;
        }
        else if (o.Toggle)
        {
            var check = new CheckBox { Style = (Style)FindResource("Toggle"), VerticalAlignment = VerticalAlignment.Center };
            check.Click += (_,_) => Edit(o, check.IsChecked == true ? 1 : 0);
            sync = () => {
                check.IsChecked = Value() == 1;
                check.IsEnabled = Value() == 1 || !RequiresMsaa();
                check.Opacity = check.IsEnabled ? 1 : .4;
                label.ToolTip = check.ToolTip = check.IsEnabled ? null : "Сначала выберите MSAA ×2 или ×4";
                ToolTipService.SetShowOnDisabled(check, true);
            };
            input = check;
        }
        else if (o.Slider)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            var slider = new Slider { Width = 180, Maximum = 100, IsSnapToTickEnabled = true, Value = Value(),
                IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center, Foreground = Accent };
            var percent = new TextBlock { Width = 72, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(slider, o.Label);
            slider.ValueChanged += (_,_) => { if (Value() != (int)slider.Value) Edit(o, (int)slider.Value); };
            panel.Children.Add(slider);
            panel.Children.Add(percent);
            sync = () => { slider.Value = Value(); percent.Text = o.Display(Value()); };
            input = panel;
        }
        else
        {
            var panel = new DockPanel { Width = 226 };
            var prev = new Button { Content = "‹", FontSize = 17, Width = 36, Height = 36, Foreground = muted };
            var next = new Button { Content = "›", FontSize = 17, Width = 36, Height = 36, Foreground = muted };
            System.Windows.Automation.AutomationProperties.SetName(prev, o.Label + ", уменьшить");
            System.Windows.Automation.AutomationProperties.SetName(next, o.Label + ", увеличить");
            DockPanel.SetDock(next,Dock.Right);
            panel.Children.Add(prev);
            panel.Children.Add(next);
            var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var text = new TextBlock { TextAlignment = TextAlignment.Center, FontWeight = FontWeights.SemiBold };
            var marks = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var _ in o.Values)
                marks.Children.Add(new Border { Width = 12, Height = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(2,2,2,0) });
            center.Children.Add(text);
            center.Children.Add(marks);
            panel.Children.Add(center);
            prev.Click += (_,_) => Edit(o,Value()-1);
            next.Click += (_,_) => Edit(o,Value()+1);
            sync = () => {
                prev.IsEnabled = Value() > 0;
                next.IsEnabled = Value() < o.Values.Length - 1;
                text.Text = o.Display(Value());
                for (int i=0;i<marks.Children.Count;i++)
                    ((Border)marks.Children[i]).Background = i == Value() ? Accent : (Brush)FindResource("LineStrong");
            };
            input = new Border { Background = tile, CornerRadius = new CornerRadius(7), Height = 36, Child = panel };
        }
        DockPanel.SetDock(input,Dock.Right);
        row.Children.Add(input);
        DockPanel.SetDock(undo, Dock.Right);
        row.Children.Add(undo);
        row.Children.Add(caption);
        var preview = new ComparisonSlot { ClipToBounds = true };
        var optionRow = new StackPanel();
        var surface = new Border
        {
            Child = row, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent
        };
        void Highlight()
        {
            bool active = surface.IsMouseOver || surface.IsKeyboardFocusWithin;
            surface.Background = active ? (Brush)FindResource("Raised") : Brushes.Transparent;
            surface.BorderBrush = active ? (Brush)FindResource("Line") : Brushes.Transparent;
            if (active) ShowHint(o);
            else if (hintOption == o) ShowHint(null);
        }
        surface.MouseEnter += (_, _) => Highlight();
        surface.MouseLeave += (_, _) => Highlight();
        surface.IsKeyboardFocusWithinChanged += (_, _) => Highlight();
        optionRow.Children.Add(surface);
        optionRow.Children.Add(preview);
        groupRows.Children.Add(new Border { Tag = o, Child = optionRow,
            BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(0, 0, 0, 1) });
        optionRows[o] = (input, preview);
        System.Windows.Automation.AutomationProperties.SetName(input, o.Label);
        refresh[o] = () => {
            bool changed = Value() != profile.Original[o];
            dot.Visibility = original.Visibility = undo.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
            bool blocked = profile.Original[o] == 1 && RequiresMsaa();
            undo.IsEnabled = !blocked;
            ToolTipService.SetShowOnDisabled(undo, true);
            undo.ToolTip = blocked ? "Сначала выберите MSAA ×2 или ×4" : "Вернуть значение из файла";
            row.ToolTip = changed ? profile.Describe(o) : null;
            sync();
        };
    }

    private void UpdateSummary()
    {
        estimatedVramMb = profile.EstimateVramMb();
        EstimateBasis.Text = "Расчёт для " + profile.ResolutionForEstimate + profile.ScaleNote;
        SavedVram.Text = $"В файле · {profile.SavedResolution ?? "1920×1080"} · ≈ {profile.EstimateVramMb(saved: true) / 1024:0.00} ГБ";
        SavedVram.Visibility = Pending > 0 ? Visibility.Visible : Visibility.Collapsed;
        DisplayWarning.Text = profile.ScreenWarning;
        DisplayWarning.Foreground = profile.Resolution == profile.SavedResolution ? muted : (Brush)FindResource("Warn");
        DisplayWarning.Visibility = string.IsNullOrEmpty(profile.ScreenWarning) ? Visibility.Collapsed : Visibility.Visible;
        UpdateVramMeter();
        foreach (var update in refresh.Values) update();
        Profiles.Update(selected);
        ShowHint(hintOption);
        if (ChangesOnly) ApplyFilter();
        StateChanged?.Invoke();
    }

    internal void ReviewDraft()
    {
        if (Pending > 0) Change(false, profile);
    }

    internal void OpenSummary()
    {
        if (Ready) new GraphicsReview(Window.GetWindow(this), profile,
            Target.Title + " · " + (Pending > 0 ? "Черновик" : "В файле") + " · " + GtaProfile.Titles[selected], ProfileTip + MemoryWarning, all: true).ShowDialog();
    }

    internal void CompareProfiles()
    {
        if (!Ready) return;
        var dialog = CreateComparison(Window.GetWindow(this));
        bool choose = dialog.ShowDialog() == true;
        if (!Ready || dialog.SourceProfile != profile) return;
        BaselineFps = dialog.BaselineFps;
        if (choose) Choose(dialog.Selected);
    }

    internal ProfileComparison CreateComparison(Window owner)
    {
        var dialog = new ProfileComparison(owner);
        ConnectPicker(dialog.GamePicker, dialog);
        void Load() => dialog.ShowProfile(Target, profile, selected, vramCapacityMb, BaselineFps);
        Load();
        dialog.GamePicker.Selected += _ =>
        {
            // Сначала общий обработчик проверяет черновик и меняет игру.
            if (!Ready) dialog.Close();
            else if (dialog.SourceProfile != profile) Load();
        };
        return dialog;
    }

    private void Compare_Click(object sender, RoutedEventArgs e) => CompareProfiles();

    internal void RestoreBackup()
    {
        if (HasBackup) Change(true, profile);
    }

    private void Restore_Click(object sender, RoutedEventArgs e) => RestoreBackup();

    private sealed class ComparisonSlot : Decorator
    {
        private static readonly DependencyProperty ExpansionProperty = DependencyProperty.Register(
            "Expansion", typeof(double), typeof(ComparisonSlot),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));

        private double Expansion => (double)GetValue(ExpansionProperty);

        // The card keeps its natural layout while the surrounding rows follow the reveal.
        protected override Size MeasureOverride(Size availableSize)
        {
            if (Child == null) return new Size();
            Child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            return new Size(Child.DesiredSize.Width, Child.DesiredSize.Height * Expansion);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Child?.Arrange(new Rect(0, 0, finalSize.Width, Child.DesiredSize.Height));
            return finalSize;
        }

        internal void Open(GtaComparison card, bool animate)
        {
            Child = card;
            IsEnabled = IsHitTestVisible = true;
            if (!animate || !IsVisible || !Motion.On)
            {
                Motion.Snap(this, ExpansionProperty, 1);
                return;
            }

            Motion.To(this, ExpansionProperty, 1, 320);
            Motion.Reveal(card, fromY: -6, fadeMs: 200, moveMs: 280);
        }

        internal void Close(bool animate)
        {
            var card = Child;
            if (!animate || !IsVisible || !Motion.On || Expansion <= 0)
            {
                Motion.Snap(this, ExpansionProperty, 0);
                Child = null;
                return;
            }

            IsEnabled = IsHitTestVisible = false;
            Motion.To(card, OpacityProperty, 0, 140);
            var collapse = new DoubleAnimation(Expansion, 0, TimeSpan.FromMilliseconds(240))
            {
                EasingFunction = Motion.Out,
                FillBehavior = FillBehavior.Stop
            };
            collapse.Completed += (_, _) => { if (Child == card) Child = null; };
            BeginAnimation(ExpansionProperty, collapse);
            SetValue(ExpansionProperty, 0d);
        }
    }
}
