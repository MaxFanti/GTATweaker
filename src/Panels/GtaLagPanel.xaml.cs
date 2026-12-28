using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using GTAOptimazer.Services;

namespace GTAOptimazer.Panels;

public partial class GtaLagPanel : UserControl
{
    private sealed record Stat(string Label, string Value);

    public event Action<string> Navigate;
    internal event Action<bool> RecordFpsChanged;
    private (int, bool, bool)? rendered;
    private LagPoint[] points = [];
    private LagPoint selected, centered;
    private bool pinned;
    private int lastSpike, previousSpike;

    public GtaLagPanel()
    {
        InitializeComponent();
        Symptoms.ItemsSource = GtaLag.Guides;
        Symptoms.SelectedIndex = 0;
    }

    private void Go(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is LagGuide guide) Navigate?.Invoke(guide.Target);
    }

    private void FpsToggle_Click(object sender, RoutedEventArgs e) =>
        RecordFpsChanged?.Invoke(FpsToggle.IsChecked == true);

    private void Source_Click(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is not LagGuide guide) return;
        try { GameLibrary.OpenAsUser(guide.Url); }
        catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), ex.Message, guide.Source); }
    }

    private static string Number(double n, string unit = "", string format = "0") =>
        double.IsFinite(n) ? n.ToString(format) + unit : "—";

    internal void Refresh(GtaLag lag, bool admin, bool enabled)
    {
        var key = (lag.Revision, admin, enabled);
        if (rendered == key) return;
        rendered = key;
        var report = lag.Report();
        points = report.Points;
        var results = GtaLag.Analyze(points);
        bool empty = points.Length == 0;
        int valid = points.Count(p => p.Fps > 0);
        FpsToggle.IsChecked = enabled;
        FpsToggle.IsEnabled = admin;
        FpsNote.Text = !admin ? "Для измерения FPS нужны права администратора."
            : lag.Active && report.Reason == "cautious" ? "В этой игре действует осторожный режим. Замеры кадров и пинга недоступны независимо от переключателя."
            : !enabled ? "Без FPS видна только нагрузка на ПК. Включите замеры для графика кадров и пинга до игрового сервера."
            : lag.Active && report.Reason == "failed" ? "PresentMon не запустился. Выключите замер и включите снова. Показатели ПК доступны."
            : "Включено для всех игр. Пинг появится, если сервер отвечает. В осторожном режиме FPS и пинг недоступны.";
        Badge.Text = lag.Active ? lag.Focused ? "Идёт замер" : "На паузе" : empty ? "Ожидание игры" : "Последняя игра";
        BadgeBox.SetResourceReference(Border.BackgroundProperty, lag.Focused ? "RedTint" : "Track");
        Badge.SetResourceReference(TextBlock.ForegroundProperty, lag.Focused ? "Accent" : "Ink2");
        Heading.Text = empty ? "Замер в GTA V" : results.FirstOrDefault()?.Guide.Title ?? "Результаты GTA V";
        Summary.Text = empty ? lag.Focused ? "Собираем первые замеры. Продолжайте играть."
            : lag.Active ? "Игра обнаружена. Переключитесь в окно игры, чтобы начать замер."
            : "Запустите GTA V или FiveM. Программа начнёт замер автоматически, когда окно игры станет активным."
            : $"{points[0].At:dd.MM.yyyy}   ·   {points[0].At:HH:mm:ss} – {points[^1].At:HH:mm:ss}   ·   Замеров в игре — {points.Length}";
        Stats.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        var gpu = new Stat("GPU · медиана", Number(GtaLag.Median(points.Select(p => p.Gpu)), "%"));
        Stats.ItemsSource = empty ? null : valid > 0
            ? new Stat[]
            {
                new("FPS · медиана", Number(GtaLag.Median(points.Select(p => p.Fps)))),
                new("Замеры с пиками", $"{points.Count(p => p.Spike)}/{valid}"),
                gpu,
                new("Пинг · медиана", Number(GtaLag.Median(points.Select(p => p.Ping)), " мс"))
            }
            : new Stat[]
            {
                new("Поток CPU · макс.", Number(points.Max(p => p.Core), "%")),
                gpu,
                new("VRAM · макс.", Number(points.Max(p => p.Vram), "%")),
                new("Мин. запас ОЗУ", Number(points.Select(p => p.Free).Where(double.IsFinite).DefaultIfEmpty(double.NaN).Min(), " ГБ", "0.0"))
            };
        Hint.Text = empty ? "" : valid > 0 ? "Пик — кадр от 50 мс и минимум втрое дольше медианы интервала. Совпадение с нагрузкой не доказывает причину."
            : !lag.Active && report.Reason == "cautious" ? "Во время этой игры осторожный режим ограничивал замеры кадров и сети."
            : !lag.Active && report.Reason == "off" ? "Во время этой игры замер FPS был выключен."
            : lag.Active && (!enabled || report.Reason is "failed" or "cautious") ? ""
            : lag.Active ? "Пока нет полных интервалов с кадрами. Вернитесь в игру и продолжите поездку."
            : "Не удалось получить полные интервалы с кадрами. Доступны показатели ПК.";
        if (!empty && !report.UniquePings) Hint.Text += " В отчёте старого формата пинг не учитывается.";
        if (!lag.Active && lag.SaveFailed) Hint.Text += " Не удалось сохранить отчёт на диск.";
        Hint.Visibility = Hint.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        lastSpike = Array.FindLastIndex(points, p => p.Spike);
        Trace.Visibility = valid > 0 ? Visibility.Visible : Visibility.Collapsed;
        Last.Visibility = Previous.Visibility = lastSpike >= 0 ? Visibility.Visible : Visibility.Collapsed;
        if (valid > 0)
        {
            // Переключение замера и завершение игры не должны сбрасывать выбранный столбец.
            int current = pinned ? Array.FindIndex(points, p => ReferenceEquals(p, centered)) : -1;
            if (current < 0) pinned = false;
            Draw(current >= 0 ? current : lastSpike >= 0 ? lastSpike : Array.FindLastIndex(points, p => p.Fps > 0));
        }
        else { pinned = false; selected = centered = null; }

        Instructions.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        FindingsTitle.Text = empty ? "Как найти причину фриза" : points.Length < 8 ? "Для разбора нужно хотя бы 8 замеров"
            : results.Length > 0 ? "Что проверить в первую очередь" : valid == 0 ? "По доступным данным причину определить не удалось" : "Явных признаков перегрузки нет";
        Findings.ItemsSource = results;
    }

    private void Last_Click(object sender, RoutedEventArgs e)
    {
        pinned = false;
        selected = null;
        Draw(lastSpike);
    }

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        pinned = true;
        Draw(previousSpike);
    }

    private void Draw(int center)
    {
        if ((uint)center >= points.Length) return;
        if (!ReferenceEquals(centered, points[center])) selected = null;
        centered = points[center];
        previousSpike = center > 0 ? Array.FindLastIndex(points, center - 1, p => p.Spike) : -1;
        Previous.IsEnabled = previousSpike >= 0;
        TraceTitle.Text = points[center].Spike ? $"Пик в {points[center].At:HH:mm:ss}" : "Время кадра";
        // Keep real gaps (e.g. returning from the desktop) out of the comparison.
        int left = center, right = center;
        while (left > 0 && center - left < 5 && (points[left].At - points[left-1].At).TotalSeconds is > 0 and < 3.5) left--;
        while (right + 1 < points.Length && right - center < 5 && (points[right+1].At - points[right].At).TotalSeconds is > 0 and < 3.5) right++;
        double max = points[left..(right + 1)].Where(p => p.PeakMs > 0).Max(p => p.PeakMs);
        Bars.Children.Clear();
        for (int i = left; i <= right; i++)
        {
            var p = points[i];
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = Number(p.PeakMs), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12 });
            var area = new Grid { Height = 65, Width = 17, Margin = new Thickness(3, 4, 3, 1) };
            area.Children.Add(new Border {
                Background = (Brush)FindResource(p.Spike ? "Accent" : "Ink3"), CornerRadius = new CornerRadius(3),
                VerticalAlignment = VerticalAlignment.Bottom, Height = p.PeakMs > 0 ? Math.Max(3, 65 * p.PeakMs / max) : 0
            });
            stack.Children.Add(area);
            var button = new Button { Content = stack, Padding = new Thickness(1,3,1,3), Tag = p, Height = 100, Margin = new Thickness(2,0,2,0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = $"{p.At:HH:mm:ss} · {Number(p.PeakMs, " мс")}" };
            AutomationProperties.SetName(button, button.ToolTip.ToString());
            button.Click += (_, _) => { pinned = true; SelectPoint(p); };
            Bars.Children.Add(button);
        }
        SelectPoint(selected != null && Array.FindIndex(points, left, right - left + 1, p => ReferenceEquals(p, selected)) >= 0
            ? selected : points[center]);
    }

    private void SelectPoint(LagPoint p)
    {
        selected = p;
        foreach (Button button in Bars.Children)
        {
            bool chosen = ReferenceEquals(button.Tag, p);
            button.SetResourceReference(BackgroundProperty, chosen ? "RedTint" : "Raised");
            button.SetResourceReference(BorderBrushProperty, chosen ? "Accent" : "LineStrong");
        }
        Detail.Text = $"{p.At:HH:mm:ss}   ·   {Number(p.Fps, " FPS")}   ·   Пик {Number(p.PeakMs, " мс")}   ·   Пинг {Number(p.Ping, " мс")}\n" +
            $"Поток CPU {Number(p.Core, "%")}   ·   GPU {Number(p.Gpu, "%")}   ·   {Number(p.Temp, " °C")}   ·   VRAM {Number(p.Vram, "%")}\n" +
            $"Доступно ОЗУ {Number(p.Free, " ГБ", "0.0")}   ·   Диск {Number(p.Disk, "%")}   ·   Игра {Number(p.Io, " МБ/с")}";
    }
}
