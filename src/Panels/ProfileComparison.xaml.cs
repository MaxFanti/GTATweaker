using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GTAOptimazer.Services;
using Preset = GTAOptimazer.Services.GtaProfile.Preset;

namespace GTAOptimazer.Panels;

public partial class ProfileComparison : Window
{
    internal int Selected { get; private set; }
    internal GtaProfile SourceProfile { get; private set; }
    internal string BaselineFps => BaseFps.Text;
    private Preset[] entries;
    private double capacity;
    private Brush Ink(string key) => (Brush)FindResource(key);

    internal ProfileComparison(Window owner)
    {
        InitializeComponent();
        if (owner.IsLoaded)
        {
            Owner = owner;
            var area = WindowFit.WorkArea(owner);
            MaxHeight = Math.Min(705, Math.Min(owner.ActualHeight - 24, area.Height - 28));
            if (area.Width < Width)
            {
                double scale = area.Width / Width;
                ((FrameworkElement)Content).LayoutTransform = new ScaleTransform(scale, scale);
            }
            WindowFit.Attach(this);
        }
    }

    internal void ShowProfile(GtaTarget target, GtaProfile profile, int selected, double capacityMb, string baseline)
    {
        GamePicker.Update(target);
        Title = "Сравнение профилей · " + target.Title;
        SourceProfile = profile;
        Selected = selected;
        capacity = capacityMb;
        string memory = capacity > 0 ? $"VRAM {capacity / 1024:0.##} ГБ" : "Объём VRAM неизвестен";
        Basis.Text = profile.ResolutionForEstimate + profile.ScaleNote + "   ·   " + memory;
        var presets = profile.ComparePresets();
        entries = selected == 4 && profile.Changes.Any()
            ? [profile.Preview(-1), profile.Preview(4), .. presets] : [profile.Preview(-1), .. presets];
        DetailRows.Children.Clear();
        if (Details.Visibility == Visibility.Visible) BuildDetails();
        if (BaselineFps != baseline) BaseFps.Text = baseline;
        else UpdateEstimates();
        SummaryScroll.ScrollToTop();
        DetailScroll.ScrollToTop();
        Explain();
    }

    private void BaseFpsChanged(object sender, TextChangedEventArgs e) => UpdateEstimates();

    private void UpdateEstimates()
    {
        if (entries == null) return;
        int? baseline = GtaComparisonData.ParseFps(BaselineFps);
        bool invalid = baseline == null && BaselineFps.Length != 0;
        FpsHint.Foreground = Ink(invalid ? "Warn" : "Ink3");
        FpsHint.Text = invalid ? "Введите целое число от 1 до 9999."
            : baseline == null ? "Введите средний FPS с настройками из файла."
            : "Прогноз относительно настроек из файла.";
        double scale = capacity > 0 ? capacity : entries.Max(p => p.Mb);
        var saved = entries[0];
        Rows.ItemsSource = entries.Select(p =>
        {
            bool file = p.Index == -1;
            bool active = p.Index == Selected || (file && Selected == 4 && !SourceProfile.Changes.Any());
            bool over = capacity > 0 && p.Mb > capacity;
            var forecast = new GtaComparisonData.Forecast(saved.Workload, saved.Workload, p.Workload, baseline);
            string title = file ? "В файле" : GtaProfile.Titles[p.Index];
            string detail = file ? SourceProfile.SavedResolution ?? "Разрешение неизвестно"
                : p.Count == 0 ? "Совпадает с файлом" : Fmt.Plural(p.Count, "изменение", "изменения", "изменений");
            string fps = file ? (baseline.HasValue ? $"{baseline} FPS" : "—") : forecast.Result;
            string change = file ? (baseline.HasValue ? "Ваш замер" : "Нет замера")
                : baseline.HasValue ? forecast.Percent : "от исходного";
            string memory = $"≈ {p.Mb / 1024:0.00} ГБ";
            string delta = over ? $"Дефицит {Math.Ceiling(p.Mb - capacity):0} МБ"
                : file ? "В файле" : $"{p.Mb - saved.Mb:+0;-0;0} МБ";
            string texture = p.Display("TextureQuality"), shadow = p.Display("ShadowQuality"), msaa = p.Display("MSAA");
            string command = active ? "Выбран" : file ? "" : "Выбрать  ›";
            return new
            {
                p.Index, File = file, Active = active, CanChoose = !file && !active,
                Title = title, Detail = detail, Msaa = msaa, Texture = texture, Shadow = shadow,
                Estimate = memory, MemoryDelta = delta, Ratio = Math.Min(1, p.Mb / scale),
                Memory = Ink(over ? "Warn" : "Ink1"), MemoryHint = Ink(over ? "Warn" : "Ink3"),
                Bar = Ink(over ? "Warn" : file ? "Ink3" : "Accent"),
                Fps = fps, Change = change,
                Performance = Ink(forecast.Ratio > 1 ? "Good" : forecast.Ratio < 1 ? "Warn" : "Ink1"),
                Command = command, CommandColor = Ink(active ? "Accent" : "Ink2"),
                Action = $"{command} {title}. {detail}. {fps}, {change}. {memory}. {delta}. Текстуры {texture}, тени {shadow}, MSAA {msaa}."
            };
        }).ToArray();
        if (Details.Visibility == Visibility.Visible) UpdateDetailHeader();
    }

    private void Explain()
    {
        Footnote.Text = Details.Visibility == Visibility.Visible
            ? "Выделены отличия от файла. Вернитесь к сводке, чтобы выбрать профиль."
            : "Выбор меняет только черновик. Прогноз FPS для сцен с упором в видеокарту.";
        if (SourceProfile.Changes.Any(o => o.Screen)) Footnote.Text += " Выбранные настройки экрана сохранятся.";
        if (capacity > 0 && entries.Any(p => p.Mb > capacity))
            Footnote.Text += " При нехватке VRAM возможны фризы.";
        if (SourceProfile.GraphicsCount != GtaProfile.Options.Length || SourceProfile.Resolution == null)
            Footnote.Text += " Оценки по неполным данным.";
    }

    private void ToggleDetails(object sender, RoutedEventArgs e)
    {
        bool open = Details.Visibility != Visibility.Visible;
        if (open)
        {
            if (DetailRows.Children.Count == 0) BuildDetails();
            UpdateDetailHeader();
        }
        Details.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Summary.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        DetailsButton.Content = open ? "К сводке" : "Все параметры";
        Explain();
    }

    private static void AddCell(Grid row, string text, bool strong, Brush ink, Preset preset = null)
    {
        double width = preset == null ? 1.56 : preset.Index == 1 ? 1.44 : 1;
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
        var value = new TextBlock
        {
            Text = text, Foreground = ink, FontSize = 13, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 7, 4, 7)
        };
        Grid.SetColumn(value, row.Children.Count);
        row.Children.Add(value);
    }

    private void UpdateDetailHeader()
    {
        DetailHeader.Children.Clear();
        DetailHeader.ColumnDefinitions.Clear();
        var saved = entries[0];
        int? baseline = GtaComparisonData.ParseFps(BaselineFps);
        AddCell(DetailHeader, "Параметр\nПрогноз FPS", true, Ink("Ink2"));
        foreach (var p in entries)
        {
            string title = p.Index == -1 ? "В файле" : GtaProfile.Titles[p.Index];
            string fps = p.Index == -1 ? (baseline.HasValue ? $"{baseline} FPS" : "—")
                : new GtaComparisonData.Forecast(saved.Workload, saved.Workload, p.Workload, baseline).Result;
            AddCell(DetailHeader, title + "\n" + fps, true, Ink(p.Index == Selected ? "Accent" : "Ink1"), p);
        }
    }

    private void BuildDetails()
    {
        foreach (var (option, saved) in SourceProfile.Original)
        {
            var row = new Grid { Background = DetailRows.Children.Count % 2 == 0 ? Ink("Raised") : Brushes.Transparent };
            AddCell(row, option.Label, false, Ink("Ink2"));
            foreach (var p in entries)
            {
                int level = p.Values[option];
                bool changed = level != saved;
                AddCell(row, option.Display(level), changed, Ink(changed ? "Accent" : "Ink2"), p);
            }
            DetailRows.Children.Add(row);
        }
    }

    private void Select_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: { } choice }) return;
        int index = Rows.Items.IndexOf(choice);
        if (index < 0 || entries[index].Index is < 0 or > 3) return;
        Selected = entries[index].Index;
        DialogResult = true;
    }
}
