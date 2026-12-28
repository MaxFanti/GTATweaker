using System.Windows;
using System.Windows.Controls;
using GTAOptimazer.Services;

namespace GTAOptimazer.Panels;

public partial class ProfilePicker : UserControl
{
    public static readonly DependencyProperty CompactProperty =
        DependencyProperty.Register(nameof(Compact), typeof(bool), typeof(ProfilePicker), new PropertyMetadata(false));
    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    internal event Action<int> Selected;

    public ProfilePicker()
    {
        InitializeComponent();
        foreach (RadioButton button in Choices.Children)
        {
            int index = Grid.GetColumn(button);
            button.Content = GtaProfile.Titles[index];
            button.ToolTip = GtaEditor.Tips[index];
        }
    }

    internal void Update(int selection)
    {
        IsEnabled = selection >= 0;
        foreach (RadioButton button in Choices.Children)
            button.IsChecked = Grid.GetColumn(button) == selection;
    }

    private void SelectProfile(object sender, RoutedEventArgs e) => Selected?.Invoke(Grid.GetColumn((RadioButton)sender));
}
