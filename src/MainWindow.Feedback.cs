using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using GTAOptimazer.Services;

namespace GTAOptimazer;

/// <summary>
/// Маленькие кнопки в заголовке окна: язык (RU/EN), тема (светлая/тёмная), обратная связь (проблема, отзыв, звезда на GitHub).
/// Тема меняется после перезапуска.
/// </summary>
public partial class MainWindow
{
    private Popup titlePopup;

    private void Theme_Click(object sender, RoutedEventArgs e) => ShowThemePicker();

    private void ChangeStyle(string id)
    {
        if (id == (Theme.Style?.Id ?? Styles.StyleCatalog.Blueprint)) return;
        SaveAndRestart(Theme.StyleKey, id);
    }

    private void SaveAndRestart(string key, string value)
    {
        settings.Set(key, value);
        settings.Save();
        App.Restart();
    }

    // ================================================================== обратная связь

    private void Feedback_Click(object sender, RoutedEventArgs e)
    {
        ShowTitlePopup(BtnFeedback, null, new[]
        {
            (L.T("Сообщить о проблеме…"), false, (Action)(() => OpenFeedback(Feedback.Kind.Problem))),
            // п. 18: идею искали в «Предложить» у устройства — теперь отдельный понятный пункт.
            (L.T("Предложить улучшение…"), false, (Action)(() => OpenFeedback(Feedback.Kind.Problem, idea: true))),
            (L.T("Оставить отзыв и оценку…"), false, (Action)(() => OpenFeedback(Feedback.Kind.Review))),
            (L.T("Поставить звезду на GitHub"), false, (Action)Feedback.OpenRepo),
        }, menu: true);
    }

    private void OpenFeedback(Feedback.Kind kind, bool idea = false)
    {
        var w = new FeedbackWindow(kind, this, admin, settings, idea);
        w.Show();
    }

    /// <summary>Небольшая панель под кнопкой заголовка: текст и кнопки (или пункты меню).</summary>
    private void ShowTitlePopup(FrameworkElement anchor, string text, (string Label, bool Primary, Action Act)[] buttons, bool menu = false)
    {
        if (titlePopup != null) titlePopup.IsOpen = false;
        var panel = new StackPanel { MaxWidth = 340 };
        if (text != null)
            panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("Body"), Foreground = (Brush)FindResource("Ink1"), Margin = new Thickness(0, 0, 0, 12) });
        var row = new WrapPanel();
        foreach (var (label, primary, act) in buttons)
        {
            var b = new Button { Content = label, Margin = menu ? new Thickness(0) : new Thickness(0, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            if (menu)
            {
                b.Style = (Style)FindResource("Link");
                b.Padding = new Thickness(2, 6, 2, 6);
                b.HorizontalContentAlignment = HorizontalAlignment.Left;
            }
            else if (primary) b.Style = (Style)FindResource("Primary");
            b.Click += (_, _) => { titlePopup.IsOpen = false; act?.Invoke(); };
            if (menu) panel.Children.Add(b); else row.Children.Add(b);
        }
        if (!menu) panel.Children.Add(row);
        titlePopup = new Popup
        {
            PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
            Child = new Border
            {
                Background = (Brush)FindResource("Raised"), BorderBrush = (Brush)FindResource("LineStrong"), BorderThickness = new Thickness(1),
                Padding = menu ? new Thickness(14, 8, 18, 8) : new Thickness(16, 14, 16, 14), Child = panel,
            },
        };
        System.Windows.Documents.TextElement.SetFontFamily(titlePopup.Child, (FontFamily)FindResource("TextFont"));
        System.Windows.Documents.TextElement.SetFontSize(titlePopup.Child, 13.5);
        System.Windows.Documents.TextElement.SetForeground(titlePopup.Child, (Brush)FindResource("Ink1"));
        titlePopup.IsOpen = true;
    }
}
