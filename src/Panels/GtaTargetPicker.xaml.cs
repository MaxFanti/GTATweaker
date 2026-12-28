using System.Windows;
using System.Windows.Controls;
using GTAOptimazer.Services;

namespace GTAOptimazer.Panels;

public partial class GtaTargetPicker : UserControl
{
    public GtaTargetPicker() => InitializeComponent();

    internal event Action<GtaTarget> Selected;

    internal void Bind(GtaTargets files)
    {
        Legacy.Tag = files.Legacy;
        Legacy.ToolTip = files.Legacy.FileName + "\nВыбор игры сохранится при следующем запуске.";
        Majestic.Tag = files.Majestic;
        Majestic.ToolTip = files.Majestic.FileName + "\nВыбор игры сохранится при следующем запуске.";
    }

    internal void Update(GtaTarget target)
    {
        Legacy.IsChecked = !target.IsMajestic;
        Majestic.IsChecked = target.IsMajestic;
    }

    private void SelectGame(object sender, RoutedEventArgs e) => Selected?.Invoke((GtaTarget)((RadioButton)sender).Tag);
}
