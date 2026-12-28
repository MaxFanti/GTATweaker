using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GTAOptimazer.Services;
using Option = GTAOptimazer.Services.GtaProfile.Option;

namespace GTAOptimazer.Panels;

public partial class GtaComparison : UserControl
{
    private GtaProfile profile;
    private Option option;
    private (int Left, int Right) frameLevels;
    private Brush ReferenceLabel => (Brush)FindResource("Ink2");
    private Brush SelectedLabel => (Brush)FindResource("Accent");
    private Brush Gain => (Brush)FindResource("Good");
    private Brush Loss => (Brush)FindResource("Warn");

    internal event Action HideRequested;
    internal string BaselineFps { get => BaseFps.Text; set => BaseFps.Text = value; }

    public GtaComparison() => InitializeComponent();

    internal void Update(GtaProfile data, Option setting)
    {
        int saved = data.Original[setting];
        int draft = data.Draft[setting];
        // Если правок ещё нет, показываем противоположный край диапазона для наглядности.
        int reference = saved != draft ? saved : saved == 0 ? setting.Values.Length - 1 : 0;
        bool offOn = setting.Toggle || ((setting.Key is "MSAA" or "ReflectionMSAA") && Math.Min(reference, draft) == 0);
        int left = offOn ? 0 : reference;
        int right = offOn ? Math.Max(reference, draft) : draft;
        if (option != setting || frameLevels.Left != left) LeftImage.Source = GtaDemoFrames.Render(setting, left);
        if (option != setting || frameLevels.Right != right) RightImage.Source = GtaDemoFrames.Render(setting, right);

        profile = data;
        option = setting;
        frameLevels = (left, right);
        LabelFrame(LeftLabel, LeftImage, left);
        LabelFrame(RightLabel, RightImage, right);

        var effect = GtaComparisonData.For(setting);
        FocusHint.Text = effect.Focus;
        EffectNote.Text = effect.Note;
        EffectNote.Visibility = string.IsNullOrEmpty(effect.Note) ? Visibility.Collapsed : Visibility.Visible;
        UpdateFps();

        void LabelFrame(TextBlock label, Image image, int level)
        {
            bool selected = level == draft;
            string role = selected ? "Выбрано" : saved == draft ? "Для сравнения" : "Из файла";
            string value = setting.Display(level);
            label.Text = offOn ? $"{value}  ·  {role}" : $"{role}  ·  {value}";
            label.Foreground = selected ? SelectedLabel : ReferenceLabel;
            label.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            System.Windows.Automation.AutomationProperties.SetName(image, setting.Label + ", " + label.Text);
        }
    }

    private void BaseFpsChanged(object sender, TextChangedEventArgs e) => UpdateFps();

    private void RequestHide(object sender, RoutedEventArgs e) => HideRequested?.Invoke();

    private void UpdateFps()
    {
        if (profile == null) return;
        int? baseline = GtaComparisonData.ParseFps(BaseFps.Text);
        bool invalid = baseline == null && BaseFps.Text.Length != 0;
        EstimateNote.Text = invalid ? "Введите целое число от 1 до 9999."
            : baseline == null ? "Введите средний FPS с настройками из файла, чтобы увидеть прогноз в кадрах в секунду."
            : "Оценка для сцен с высокой нагрузкой на видеокарту. Проверьте результат в игре.";
        EstimateNote.Foreground = invalid ? Loss : (Brush)FindResource("Ink3");
        double saved = GtaComparisonData.Workload(profile, profile.Original);
        double draft = GtaComparisonData.Workload(profile, profile.Draft);
        // Если пользователь вернул исходное значение, второй кадр остаётся примером.
        // Нельзя показывать изменение FPS относительно этого искусственного примера.
        int original = profile.Original[option];
        double optionBefore = GtaComparisonData.Workload(profile, profile.Draft, option, original);
        var local = new GtaComparisonData.Forecast(saved, optionBefore, draft, baseline);
        var total = new GtaComparisonData.Forecast(saved, saved, draft, baseline);
        bool changed = original != profile.Draft[option];
        OptionFps.Text = !changed ? "Параметр как в файле" : local.Ratio == 1
            ? "Эффект неактивен" : "Параметр  ≈ " + local.Delta;
        ProfileFps.Text = "Профиль  " + (baseline.HasValue ? $"{total.Result} ({total.Percent})" : "≈ " + total.Percent);
        OptionFps.Foreground = ColorFor(local.Ratio);
        ProfileFps.Foreground = ColorFor(total.Ratio);

        TextureMemory.Visibility = option.Key == "TextureQuality" ? Visibility.Visible : Visibility.Collapsed;
        if (option.Key == "TextureQuality")
        {
            var before = new Dictionary<Option, int>(profile.Draft) { [option] = original };
            double mb = profile.EstimateVramMb();
            double diff = mb - profile.EstimateVramMb(values: before);
            TextureMemory.Text = $"VRAM ≈ {mb / 1024:0.00} ГБ" + (changed ? $"  ·  {diff:+0;-0;0} МБ при смене текстур" : "");
        }
        Brush ColorFor(double ratio) => ratio > 1 ? Gain : ratio < 1 ? Loss : Foreground;
    }

}
