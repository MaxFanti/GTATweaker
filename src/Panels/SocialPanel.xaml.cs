using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GTAOptimazer.Services;

namespace GTAOptimazer.Panels;

public partial class SocialPanel : UserControl
{
    private readonly DispatcherTimer feedback = new() { Interval = TimeSpan.FromSeconds(2.5) };

    public SocialPanel()
    {
        InitializeComponent();
        feedback.Tick += (_, _) =>
        {
            feedback.Stop();
            CopyLabel.Text = "Скопировать";
        };
    }

    private void FitContent(object sender, SizeChangedEventArgs e)
    {
        // Ограничиваем высоту панорам, чтобы на узких окнах машина не заходила за текст.
        double width = e.NewSize.Width;
        bool compact = e.NewSize.Height < 500;
        Body.MaxHeight = Math.Clamp(width * .62 + 80, 500, 835);
        Body.Margin = compact ? new Thickness(0, 8, 0, 8) : new Thickness(0, 20, 0, 20);
        Registration.Margin = compact ? new Thickness(0, 10, 0, 10) : new Thickness(0, 24, 0, 20);
        Hero.Margin = new Thickness(width < 900 ? 20 : 32, 10, 12, 10);
        Title.FontSize = Math.Clamp(width / 22, 36, 52);
        Invitation.FontSize = width < 900 ? 15 : 17;
        Majestic.FontSize = Russia.FontSize = Math.Clamp(width / 42, 20, 27);
    }

    private void OpenLink(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string url }) return;
        try { GameLibrary.OpenAsUser(url); }
        catch (Exception ex)
        {
            Log.Error("переход по ссылке Fanti Games", ex);
            MessageBox.Show(Window.GetWindow(this), "Не удалось открыть ссылку.\n" + url,
                "Fanti Games", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CopyPromo(object sender, RoutedEventArgs e) => CopyCode(Clipboard.SetText);

    internal void CopyCode(Action<string> copy)
    {
        feedback.Stop();
        try
        {
            copy(Promo.Text);
            CopyLabel.Text = "Скопировано";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            CopyLabel.Text = "Буфер занят";
        }
        feedback.Start();
    }
}
