using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GTAOptimazer.Services;

namespace GTAOptimazer;

/// <summary>
/// Первичный осмотр: при первом запуске проходит по системе (железо, Windows, игры, сеть, журналы) и показывает
/// паспорт ПК и замечания со ссылками на разделы программы. Ничего не меняет.
/// Осмотр начинается сам, когда окно загрузится.
/// </summary>
public partial class ScanWindow : Window
{
    /// <summary>Осмотр закончен и результаты показаны (не вызывается, если окно закрыли раньше).</summary>
    public event Action<ScanReport> Completed;

    /// <summary>Результат осмотра; null, пока осмотр идёт.</summary>
    public ScanReport Report { get; private set; }

    // Минимальная длительность шага на экране: чтобы список успевали прочитать, а не видели мелькание.
    private const int StepMs = 320;

    private static readonly string[] StepHints =
    {
        L.T("модель, ядра и частота"), L.T("модель, драйвер и видеопамять"), L.T("планки, частота и каналы"), L.T("модель и версия BIOS"),
        L.T("диски, свободное место и состояние"), L.T("разрешение и частота обновления"), L.T("версия, схема питания и игровые настройки"),
        L.T("игры в Steam, Epic Games и других лаунчерах"), L.T("установленные программы и автозагрузка"), L.T("пинг до роутера и до интернета"),
        L.T("временные файлы и кэш"), L.T("сбои и ошибки за 7 дней"),
    };

    private static readonly string[] StepIcons =
    {
        "IcoCpu", "IcoGpu", "IcoRam", "IcoBoard", "IcoDrive", "IcoDisplay",
        "IcoWindow", "IcoGamepad", "IcoOverview", "IcoNet", "IcoClean", "IcoLayers",
    };

    private sealed record StepView(string Title, Geometry Icon, string Summary, Geometry Mark, Brush Tone, string Status,
        bool Running = false, bool Expanded = false);

    private readonly CancellationTokenSource cancel = new();
    private readonly List<ContentPresenter> rows = new();
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Stopwatch watch = new();
    private bool started;

    public ScanWindow()
    {
        InitializeComponent();
        WindowFit.Attach(this);
        Motion.Init(this);

        StackPanel[] groups = { CoreSteps, DevicesSteps, SoftwareSteps, ServiceSteps };
        for (int i = 0; i < SystemScan.StepTitles.Length; i++)
        {
            var row = new ContentPresenter
            {
                MinHeight = 40, ContentTemplate = (DataTemplate)FindResource("ScanStep"),
                Content = new StepView(L.T(SystemScan.StepTitles[i]), (Geometry)FindResource(StepIcons[i]), null,
                    (Geometry)FindResource("Waiting"), (Brush)FindResource("Ink4"), L.T("В очереди")),
            };
            rows.Add(row);
            groups[i / 3].Children.Add(row);
        }
        StepCounter.Text = L.F("Шаг {0} из {1}", 1, rows.Count);
        clock.Tick += (_, _) => Elapsed.Text = FormatTime(watch.Elapsed);
        Loaded += OnLoaded;
        Closed += (_, _) => { cancel.Cancel(); clock.Stop(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && Report != null) Close(); };
    }

    private static string FormatTime(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    private void ScanPhase_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        StepGroups.Columns = e.NewSize.Width < 744 ? 1 : 2;
        double height = e.NewSize.Height >= 458 ? 44 : e.NewSize.Height >= 434 ? 40 : 36;
        foreach (var row in rows) row.MinHeight = height;
        rows.FirstOrDefault(row => row.Content is StepView { Running: true })?.BringIntoView();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (started) return;
        started = true;
        watch.Start();
        clock.Start();
        ScanReport report = null;
        try
        {
            report = await SystemScan.RunAsync(p => Dispatcher.BeginInvoke(new Action(() => OnProgress(p))), cancel.Token, StepMs);
        }
        catch (Exception ex) { Log.Error("первичный осмотр", ex); }
        if (cancel.IsCancellationRequested) return;
        watch.Stop();
        clock.Stop();
        if (report != null)
        {
            NowText.Text = L.T("Готовим отчёт…");
            await Task.Delay(Motion.On ? 500 : 100);
            if (cancel.IsCancellationRequested) return;
        }
        ShowResults(report);
        if (report != null)
        {
            try { Completed?.Invoke(report); } catch (Exception ex) { Log.Error("завершение осмотра", ex); }
        }
    }

    internal void OnProgress(ScanProgress p)
    {
        if (p.Index < 0 || p.Index >= rows.Count || cancel.IsCancellationRequested || Report != null) return;
        var row = rows[p.Index];
        if (!p.Done)
        {
            var step = (StepView)row.Content;
            row.Content = step with
            {
                Running = true, Summary = L.T("Проверяем…"), Status = L.T("Идёт проверка"),
                Mark = (Geometry)FindResource("IcoSync"), Tone = (Brush)FindResource("GroupPink")
            };
            StepCounter.Text = L.F("Шаг {0} из {1}", p.Index + 1, rows.Count);
            NowText.Text = step.Title + " · " + StepHints[p.Index];
            row.BringIntoView();
            return;
        }

        SetResult(row, p.Summary, p.Worst, p.Failed, expanded: false);
        Motion.To(Progress, Meter.ValueProperty, (p.Index + 1) / (double)rows.Count, Motion.Normal);
    }

    private void SetResult(ContentPresenter row, string summary, Severity level, bool failed, bool expanded)
    {
        var (icon, tone, status) = failed ? ("IcoFailure", "Warn", "Не проверено") : level switch
        {
            Severity.Bad => ("IcoFailure", "Bad", "Серьёзное замечание"),
            Severity.Warn => ("IcoFailure", "Warn", "Важное замечание"),
            Severity.Info => ("IcoInfo", "GroupBlue", "К сведению"),
            _ => ("Checked", "GroupMint", "Проверено")
        };
        row.Content = ((StepView)row.Content) with
        {
            Running = false, Expanded = expanded, Summary = failed || string.IsNullOrWhiteSpace(summary) ? L.T(status) : summary,
            Mark = (Geometry)FindResource(icon), Tone = (Brush)FindResource(tone), Status = L.T(status)
        };
    }

    internal void ShowResults(ScanReport report)
    {
        Report = report;
        Progress.Visibility = Visibility.Collapsed;
        CancelButton.Visibility = Visibility.Collapsed;
        DoneButton.Visibility = Visibility.Visible;
        DoneButton.Focus();
        Elapsed.Text = FormatTime(report?.Duration ?? watch.Elapsed);
        FooterText.Text = L.T("Системные настройки и файлы не изменены.");
        ReportToggle.Visibility = report == null ? Visibility.Collapsed : Visibility.Visible;
        ShowSummary(true);

        PassportList.Children.Clear();
        FindingList.Children.Clear();
        Tally.Children.Clear();
        if (report == null)
        {
            Heading.Text = L.T("Осмотр прерван");
            NowText.Text = L.T("Не удалось получить результаты.");
            StepCounter.Text = "";
            PassportList.Children.Add(Hint(L.T("Данные о компьютере недоступны.")));
            FindingList.Children.Add(FindingRow(new ScanFinding
            {
                Severity = Severity.Warn, Title = L.T("Проверка не завершена"),
                Detail = L.T("Откройте «Диагностику» и повторите осмотр всей системы.")
            }));
            return;
        }

        var failed = new List<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            var result = report.Steps.FirstOrDefault(s => s.Index == i);
            bool missing = result == null || result.Error != null;
            if (missing) failed.Add(L.T(SystemScan.StepTitles[i]));
            SetResult(rows[i], result?.Summary, result?.Worst ?? Severity.Ok, missing, expanded: true);
        }
        StepCounter.Text = L.F("Проверено {0} из {1}", rows.Count - failed.Count, rows.Count);
        NowText.Text = failed.Count > 0
            ? L.F("Осмотр выполнен частично · {0:d}", report.At)
            : L.F("Осмотр завершён · {0:d}", report.At);

        foreach (var line in report.Passport) PassportList.Children.Add(PassportRow(line));
        if (report.Passport.Count == 0) PassportList.Children.Add(Hint(L.T("Данные о компьютере недоступны.")));

        void Count(Severity level, PkKind kind, string label)
        {
            int count = report.Count(level);
            if (count > 0) Tally.Children.Add(new StatusPill
            {
                Text = L.T(label) + " · " + count, Kind = kind, Margin = new Thickness(0, 10, 7, 0)
            });
        }
        Count(Severity.Bad, PkKind.Bad, "Серьёзные");
        Count(Severity.Warn, PkKind.Warn, "Важные");
        Count(Severity.Info, PkKind.Neutral, "К сведению");

        if (failed.Count > 0)
            FindingList.Children.Add(FindingRow(new ScanFinding
            {
                Severity = Severity.Warn,
                Title = Fmt.Plural(failed.Count, "проверка не выполнена", "проверки не выполнены", "проверок не выполнено"),
                Detail = L.F("Не удалось проверить {0}. Повторите осмотр позже.", string.Join(", ", failed.Select(t => "«" + t + "»")))
            }));
        foreach (var finding in report.Findings) FindingList.Children.Add(FindingRow(finding));
        if (report.Findings.Count == 0 && failed.Count < rows.Count)
            FindingList.Children.Add(FindingRow(new ScanFinding
            {
                Severity = Severity.Ok,
                Title = failed.Count == 0 ? L.T("Замечаний нет") : L.T("В выполненных проверках замечаний нет"),
                Detail = L.T("Чтобы оценить работу компьютера под нагрузкой, запишите игровую сессию во вкладке «Фризы и FPS».")
            }));
        Motion.Reveal(ResultPhase, 0, 6);
    }

    private void ReportToggle_Click(object sender, RoutedEventArgs e) => ShowSummary(ResultPhase.Visibility != Visibility.Visible);

    private void ShowSummary(bool summary)
    {
        Heading.Text = summary ? L.T("Результаты осмотра") : L.T("Все проверки");
        ReportToggle.Content = summary ? L.T("Все проверки") : L.T("К результатам");
        ResultPhase.Visibility = summary ? Visibility.Visible : Visibility.Collapsed;
        ScanPhase.Visibility = summary ? Visibility.Collapsed : Visibility.Visible;
        if (!summary) ScanPhase.ScrollToHome();
    }

    private static TextBlock Hint(string text)
    {
        var hint = new TextBlock { Text = text, Margin = new Thickness(0, 4, 0, 0) };
        hint.SetResourceReference(StyleProperty, "SystemHint");
        return hint;
    }

    private static Border ReportRow(UIElement child)
    {
        var row = new Border { Child = child, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 12, 0, 12) };
        row.SetResourceReference(Border.BorderBrushProperty, "Line");
        return row;
    }

    private static Border PassportRow(PassportLine line)
    {
        var panel = new DockPanel();
        var label = Hint(line.Label);
        label.Width = 105;
        label.Margin = new Thickness(0, 0, 8, 0);
        panel.Children.Add(label);
        var value = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19, FontSize = 14 };
        var parts = line.Value.Split('\n');
        value.Inlines.Add(new Run(parts[0]) { FontWeight = FontWeights.SemiBold });
        foreach (var part in parts.Skip(1))
        {
            value.Inlines.Add(new LineBreak());
            var detail = new Run(part) { FontSize = 13 };
            detail.SetResourceReference(TextElement.ForegroundProperty, "Ink2");
            value.Inlines.Add(detail);
        }
        panel.Children.Add(value);
        return ReportRow(panel);
    }

    private Border FindingRow(ScanFinding f)
    {
        var panel = new DockPanel();
        panel.Children.Add(new Panels.SevMark { Level = f.Severity, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 12, 0) });
        var stack = new StackPanel();
        panel.Children.Add(stack);
        stack.Children.Add(new TextBlock { Text = f.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var detail = Hint(f.Detail);
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Ink2");
        stack.Children.Add(detail);

        var actions = new WrapPanel();
        void ActionButton(string caption, Action open)
        {
            var button = new Button { Content = caption, Margin = new Thickness(0, 9, 8, 0), FontSize = 12.5, Height = 32 };
            button.SetResourceReference(StyleProperty, "HomeAction");
            button.Click += (_, _) => open();
            actions.Children.Add(button);
        }
        if (!string.IsNullOrEmpty(f.Kind) && LogMarks.Kinds.ContainsKey(f.Kind))
            ActionButton(L.T("Подробнее и что делать"), () =>
                new LogDetailsWindow(this, f.Kind, f.Title, f.Severity, null, LogMarks.Settings).Show());
        if (Owner is MainWindow main && main.CanOpenPage(f.Link))
        {
            string target = L.T(f.Link[4..]);
            ActionButton(L.F("Открыть «{0}»", target), () => { main.OpenTarget(f.Link); Close(); });
        }
        stack.Children.Add(actions);
        return ReportRow(panel);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ───────────────────────────── отдельный запуск ─────────────────────────────

    /// <summary>
    /// Показать окно осмотра без главного окна (для проверки): создаёт ресурсы программы, если их ещё нет,
    /// и ждёт закрытия окна. Вызывать из потока STA.
    /// </summary>
    public static void RunStandalone()
    {
        if (Application.Current == null)
        {
            // Нужны только ресурсы App.xaml. Конструктор Application ставит в очередь диспетчера вызов OnStartup,
            // который открыл бы главное окно, — эту операцию снимаем с очереди, пока она не выполнилась.
            var dispatcher = Dispatcher.CurrentDispatcher;
            var posted = new List<DispatcherOperation>();
            DispatcherHookEventHandler hook = (_, e) => posted.Add(e.Operation);
            dispatcher.Hooks.OperationPosted += hook;
            App app;
            try { app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; }
            finally { dispatcher.Hooks.OperationPosted -= hook; }
            foreach (var op in posted) op.Abort();
            app.InitializeComponent();
        }
        var window = new ScanWindow { WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowInTaskbar = true };
        var frame = new DispatcherFrame();
        window.Closed += (_, _) => frame.Continue = false;
        window.Show();
        Dispatcher.PushFrame(frame);
    }
}
