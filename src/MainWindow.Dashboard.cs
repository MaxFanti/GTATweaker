using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GTAOptimazer.Services;

namespace GTAOptimazer;

public partial class MainWindow
{
    private enum HomeSection { Summary, Graphics, Hardware, Lag }
    private HomeSection expanded;
    private int toolSelection = PgTweaks;

    private void ShowHome(HomeSection section = HomeSection.Summary)
    {
        expanded = section;
        if (page != PgOverview) OverviewTab.IsChecked = true;
        bool summary = section == HomeSection.Summary;
        bool hardware = section == HomeSection.Hardware;

        HomeSummary.Visibility = summary ? Visibility.Visible : Visibility.Collapsed;
        HomeDetails.Visibility = summary ? Visibility.Collapsed : Visibility.Visible;
        GraphicsEditor.Visibility = section == HomeSection.Graphics ? Visibility.Visible : Visibility.Collapsed;
        bool lag = section == HomeSection.Lag;
        LagPanel.Visibility = lag ? Visibility.Visible : Visibility.Collapsed;
        if (lag) LagPanel.Refresh(gtaLag, admin, settings.RecordFps);
        HardwareDetails.Visibility = ComputerFacts.Visibility = DetailsScan.Visibility = hardware ? Visibility.Visible : Visibility.Collapsed;
        var active = section switch
        {
            HomeSection.Hardware => HardwareTab,
            HomeSection.Lag => LagTab,
            HomeSection.Graphics => GraphicsTab,
            _ => OverviewTab
        };
        active.IsChecked = true;
        if (!IsKeyboardFocusWithin || Keyboard.FocusedElement is UIElement { IsVisible: false }) active.Focus();
        UpdateSheetNo();
        ShowDetails(null);
        if (summary) HomeScroll.ScrollToTop();
    }

    private void Home_Click(object sender, RoutedEventArgs e) => ShowHome();

    private void ShowLag_Click(object sender, RoutedEventArgs e) => ShowHome(HomeSection.Lag);

    private void LagNavigate(string target) => OpenTarget("tab:" + target);

    private void ShowEditor_Click(object sender, RoutedEventArgs e) => ShowHome(HomeSection.Graphics);

    private void CompareProfiles_Click(object sender, RoutedEventArgs e) => GraphicsEditor.CompareProfiles();

    private async void CopyGamePath_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(GraphicsEditor.Target.FileName); CopyGamePath.Content = "Путь скопирован"; }
        catch (System.Runtime.InteropServices.COMException) { CopyGamePath.Content = "Буфер обмена занят"; }
        CopyGamePath.IsEnabled = false;
        await Task.Delay(1800);
        CopyGamePath.Content = "Скопировать путь";
        CopyGamePath.IsEnabled = true;
    }

    private void ShowHardware_Click(object sender, RoutedEventArgs e) => ShowHome(HomeSection.Hardware);

    private void OpenTools_Click(object sender, RoutedEventArgs e) => SelectTab(toolSelection);

    private void BackToHome_Click(object sender, RoutedEventArgs e) => BackToSummary();

    private void BackToSummary()
    {
        var target = expanded switch
        {
            HomeSection.Lag => OpenLag,
            HomeSection.Hardware => OpenHardware,
            _ => GraphicsEditor.Ready ? OpenEditor : QuickReview
        };
        ShowHome();
        target.Focus();
    }

    private void WindowLayoutChanged(object sender, SizeChangedEventArgs e)
    {
        // Сначала уменьшаем отступы. Viewbox нужен только для дополнительного масштабирования.
        bool narrow = e.NewSize.Width < 1030;
        HeaderRow.Margin = new Thickness(narrow ? 18 : 28, 0, 0, 0);
        Brand.Margin = new Thickness(0, 0, narrow ? 12 : 22, 0);
        BrandTitle.FontSize = narrow ? 14 : 16.5;
        foreach (var tab in Tabs.Children.OfType<RadioButton>())
        {
            tab.FontSize = narrow ? 14 : 15;
            tab.Padding = new Thickness(narrow ? 7 : 10, 0, narrow ? 7 : 10, 0);
        }
    }

    private void HomeSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Keep the car in frame and the profile actions visible on short laptop screens.
        double h = e.NewSize.Height, w = e.NewSize.Width;
        bool compact = h < 665;
        double gap = h < 540 ? 9 : compact ? 14 : 23;
        HomeBody.Margin = new Thickness(0, gap, 29, gap);
        ProfileBlock.Margin = HomeColumns.Margin = new Thickness(0, gap, 0, 0);
        QuickProfiles.Compact = compact;
        double heroHeight = Math.Clamp(h * .31, 155, 264);
        GameBanner.MinHeight = heroHeight;
        Coupe.Width = Math.Min(w * .55, heroHeight * 2.85);
        GameCopy.MaxWidth = w * .46;
        GameCopy.Margin = compact ? new Thickness(22, 10, 0, 10) : new Thickness(30, 18, 0, 18);
        HeroButtons.Margin = new Thickness(0, compact ? 12 : 22, 0, 0);
        HomeTitle.FontSize = compact || w < 1050 ? 21 : 26;
        double rowHeight = h < 540 ? 44 : compact ? 48 : Math.Clamp((h - heroHeight - 297) / 3, 54, 76);
        foreach (var row in StatusRows.Children.OfType<Button>()) row.Height = rowHeight;
        FitHardwareRows(rowHeight);
    }

    private void FitHardwareRows(double height)
    {
        double rowHeight = Math.Max(44, height * 3 / (2 + gpuRows.Count));
        GpuRows.Tag = rowHeight;
        foreach (var row in HardwareSummary.Children.OfType<Button>()) row.Height = rowHeight;
    }

    private void Group_Click(object sender, RoutedEventArgs e)
    {
        FilterQuery.Clear();
        ((RadioButton)sender).IsChecked = true;
        GraphicsEditor.Filter(GraphicsStrip.Children.IndexOf((UIElement)sender), "");
    }

    private void ClearFilter_Click(object sender, RoutedEventArgs e)
    {
        FilterQuery.Clear();
        FilterQuery.Focus();
    }

    private void FilterChanged(object sender, TextChangedEventArgs e)
    {
        bool empty = FilterQuery.Text.Length == 0;
        SearchPrompt.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClearFilter.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (!empty) ((RadioButton)GraphicsStrip.Children[0]).IsChecked = true;
        GraphicsEditor.Filter(0, FilterQuery.Text.Trim());
    }

    private void UpdateQuickProfile()
    {
        bool ready = GraphicsEditor.Ready;
        bool backup = GraphicsEditor.HasBackup;
        int count = GraphicsEditor.Pending;
        string changes = Fmt.Plural(count, "изменение", "изменения", "изменений");
        ChangedLink.Content = count > 0 ? $"Изменённые ({count})" : "Изменённые";
        QuickProfiles.Update(ready ? GraphicsEditor.Selection : -1);
        ProfileBlock.Visibility = OpenEditor.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        StartMeasuring.Visibility = SetupTip.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        var target = GraphicsEditor.Target;
        GamePicker.Update(target);
        ConfigStatus.ToolTip = GamePath.ToolTip = GamePath.Text = target.FileName;
        ConfigStatus.Text = ready ? "Файл загружен" : "Файл недоступен";
        FileDot.Fill = (Brush)FindResource(ready ? "Good" : "Warn");
        QuickHint.Text = ready ? "В файле   ·   " + GraphicsEditor.SavedSummary : GraphicsEditor.ProblemMessage;
        BackupIcon.Stroke = (Brush)FindResource(backup ? "Good" : "Ink3");
        BackupStatus.Text = backup ? "Восстановить исходные настройки"
            : "Создадим при первом применении";
        RestoreProfile.ToolTip = GtaProfile.Backup(target.FileName);
        RestoreProfile.IsEnabled = backup;
        BackupArrow.Visibility = MenuRestore.Visibility = backup ? Visibility.Visible : Visibility.Collapsed;
        DraftHint.Text = ready ? GraphicsEditor.ProfileTip : "";
        QuickReview.Content = ready ? count > 0 ? "Применить профиль" : "Сводка профиля" : "Проверить снова";
        QuickReview.Background = (Brush)FindResource(ready ? "Track" : "Majestic");
        QuickReview.Foreground = (Brush)FindResource(ready ? "Ink1" : "Base");
        QuickReview.Margin = ready ? new Thickness(15, 0, 0, 0) : new Thickness();
        QuickReset.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (count == 0 && ChangedLink.IsChecked == true)
        {
            ((RadioButton)GraphicsStrip.Children[0]).IsChecked = true;
            GraphicsEditor.Filter(0, "");
        }
        if (page == PgOverview && expanded == HomeSection.Graphics)
            SubBar.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        FooterTitle.Text = count > 0 ? $"{target.Title} · {changes}" : target.Title + " · Из файла";
        FooterNote.Text = ready ? GraphicsEditor.ProfileSummary : "";
        UpdateMainAction();
    }

    private void UpdateMainAction()
    {
        bool editor = page == PgOverview && expanded == HomeSection.Graphics;
        bool draft = GraphicsEditor.Pending > 0;
        DraftBar.Visibility = GraphicsEditor.Ready && (editor || draft) ? Visibility.Visible : Visibility.Collapsed;
        ActionTitle.Text = draft ? "ПРИМЕНИТЬ ПРОФИЛЬ" : "СВОДКА ПРОФИЛЯ";
        MainAction.ToolTip = draft ? "Проверить изменения перед применением (Ctrl+Enter)" : "Посмотреть все значения из файла";
    }

    private void MainAction_Click(object sender, RoutedEventArgs e)
    {
        if (GraphicsEditor.Pending > 0) GraphicsEditor.ReviewDraft();
        else GraphicsEditor.OpenSummary();
    }

    private void QuickReview_Click(object sender, RoutedEventArgs e)
    {
        if (GraphicsEditor.Ready) MainAction_Click(sender, e);
        else GraphicsEditor.Refresh(true);
    }

    private void QuickReset_Click(object sender, RoutedEventArgs e)
    {
        if (GraphicsEditor.Pending == 0 || ConfirmDiscard(false)) GraphicsEditor.Refresh(true);
    }

    private bool ConfirmDiscard(bool exit, Window owner = null)
    {
        string title = exit ? "Выйти без сохранения?" : "Сбросить черновик?";
        string message = exit ? "После выхода несохранённые правки графики исчезнут. Файл игры останется без изменений."
            : "Несохранённые правки исчезнут. Редактор заново прочитает настройки из файла игры.";
        return new Panels.GraphicsReview(owner ?? this, null, title, message, exit ? "Выйти" : "Сбросить").ShowDialog() == true;
    }
    private void RestoreProfile_Click(object sender, RoutedEventArgs e) => GraphicsEditor.RestoreBackup();

    private void Actions_Click(object sender, RoutedEventArgs e)
    {
        ActionsPopup.IsOpen = true;
        ActionsPopup.Child.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    private void ActionKeys(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        ActionsPopup.IsOpen = false;
        ActionsButton.Focus();
        e.Handled = true;
    }

    private void ActionMenu_Click(object sender, RoutedEventArgs e)
    {
        ActionsPopup.IsOpen = false;
        switch ((e.OriginalSource as Button)?.Tag)
        {
            case "editor": ShowHome(HomeSection.Graphics); break;
            case "profile": GraphicsEditor.OpenSummary(); break;
            case "restore": GraphicsEditor.RestoreBackup(); break;
            case "check": ShowScan(); break;
        }
    }

    private void PushMeters()
    {
        double memory = total > 0 ? 100 * (1 - avail / total) : double.NaN;
        CpuPercent.Text = Percent(load);
        RamPercent.Text = Percent(memory);
        CpuTrace.Push(load);
        foreach (var row in gpuRows) row.Trace.Push(row.Card.Load);
        RamTrace.Push(memory);
        static string Percent(double value) => double.IsFinite(value) ? $"{value:0}%" : "—";
    }
}

/// <summary>Последние 24 замера на общей шкале загрузки от 0 до 100%.</summary>
public sealed class UsageTrace : FrameworkElement
{
    private readonly Queue<double> points = new();

    public Color LineColor { get; set; }

    internal void Push(double value)
    {
        if (points.Count >= 24) points.Dequeue();
        if (double.IsFinite(value)) points.Enqueue(Math.Clamp(value, 0, 100));
        else points.Clear();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 10 || ActualHeight < 10) return;
        var color = LineColor;
        var guide = new Pen(new SolidColorBrush(Color.FromArgb(52, color.R, color.G, color.B)), 1);
        double width = ActualWidth - 6, height = ActualHeight - 8;
        double bottom = height + 4;
        dc.DrawLine(guide, new Point(3, height / 2 + 4), new Point(width + 3, height / 2 + 4));
        dc.DrawLine(guide, new Point(3, bottom), new Point(width + 3, bottom));
        if (points.Count == 0) return;

        var ink = new SolidColorBrush(color);
        var line = new Pen(ink, 1.6) { LineJoin = PenLineJoin.Round };
        var area = new LinearGradientBrush(Color.FromArgb(65, color.R, color.G, color.B),
            Color.FromArgb(7, color.R, color.G, color.B), 90);
        var samples = points.Select((v, i) => new Point(3 + width * (24 - points.Count + i) / 23,
            bottom - height * v / 100)).ToArray();
        if (samples.Length > 1)
        {
            var curve = new StreamGeometry();
            using (var ctx = curve.Open())
            {
                ctx.BeginFigure(new Point(samples[0].X, bottom), true, false);
                ctx.LineTo(samples[0], false, false);
                for (int i = 1; i < samples.Length; i++)
                {
                    var a = samples[i - 1];
                    var b = samples[i];
                    double mid = (a.X + b.X) / 2;
                    ctx.BezierTo(new Point(mid,a.Y), new Point(mid,b.Y), b, true, true);
                }
                ctx.LineTo(new Point(samples[^1].X, bottom), false, false);
            }
            dc.DrawGeometry(area, line, curve);
        }
        dc.DrawEllipse(ink, null, samples[^1], 2.3, 2.3);
    }
}
