using System.Windows;
using GTAOptimazer.Services;

namespace GTAOptimazer.Panels;

public partial class GraphicsReview : Window
{
    internal GraphicsReview(Window owner, GtaProfile profile, string title, string explanation, string confirm = null, bool all = false)
    {
        InitializeComponent();
        if (owner.IsLoaded)
        {
            Owner = owner;
            MaxHeight = Math.Min(760, Math.Min(owner.ActualHeight - 36, WindowFit.WorkArea(owner).Height - 30));
            WindowFit.Attach(this);
        }
        Heading.Text = title;
        Explanation.Text = explanation;
        Confirm.Visibility = confirm == null ? Visibility.Collapsed : Visibility.Visible;
        Confirm.Content = confirm;
        if (confirm == null) Cancel.Content = "Закрыть";
        if (profile == null) Table.Visibility = Visibility.Collapsed;
        else
        {
            Count.Text = Fmt.Plural(profile.Changes.Count(), "изменение", "изменения", "изменений");
            Rows.ItemsSource = (all ? profile.Draft.Keys : profile.Changes).Select(o => new
            {
                Title = o.Label,
                Before = o.Display(profile.Original[o]),
                After = o.Display(profile.Draft[o]),
                Changed = profile.Original[o] != profile.Draft[o]
            }).ToArray();
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
