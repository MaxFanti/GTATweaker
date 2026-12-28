using System.Windows;
using System.Windows.Media;
using GTAOptimazer.Services;

namespace GTAOptimazer;

public class BootSlowVm
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
}

/// <summary>Показатели загрузки Windows.</summary>
public partial class MainWindow
{
    // ================================================================== загрузка Windows
    private bool bootLoaded;

    private void LoadBoot()
    {
        if (bootLoaded) return;
        bootLoaded = true;
        Task.Run(() =>
        {
            BootReport r;
            try { r = BootPerf.Read(); } catch (Exception ex) { r = new BootReport { Error = ex.Message }; }
            OnUi(() => ShowBoot(r));
        });
    }

    private void ShowBoot(BootReport r)
    {
        if (r.Boots.Count == 0)
        {
            BootSeconds.Visibility = Visibility.Collapsed;
            BootCaption.Margin = new Thickness(0, 8, 0, 0);
            BootCaption.Text = r.LastBoot > DateTime.MinValue ? L.F("Windows запущена {0:d MMMM, HH:mm}.", r.LastBoot) : "";
            BootChart.Visibility = Visibility.Collapsed;
            BootSlow.ItemsSource = null;
            BootNote.Text = r.Error ?? L.T("Замеров загрузки в журнале нет: Windows записывает их только при полной загрузке, а не при выходе из сна.");
            return;
        }
        var last = r.Boots[^1];
        BootSeconds.Visibility = Visibility.Visible;
        BootCaption.Margin = new Thickness(0);
        BootSeconds.Value = Math.Round(last.Seconds);
        BootSeconds.Foreground = last.Seconds >= 90 ? Palette.Warn : Palette.Ink1;
        BootCaption.Text = L.F("последняя полная загрузка {0:d MMMM, HH:mm}: рабочий стол через {1:0} с, догрузка программ — ещё {2:0} с", last.At, last.MainSeconds, last.PostSeconds);
        if (r.Boots.Count >= 2)
        {
            BootChart.Visibility = Visibility.Visible;
            BootChart.SetData(r.Boots.Select(b => b.Seconds).ToArray());
        }
        else BootChart.Visibility = Visibility.Collapsed;
        BootSlow.ItemsSource = r.Slow.Select(x => new BootSlowVm { Name = x.Name, Kind = x.Kind, Text = L.F("+{0:0.#} с", x.Seconds) }).ToList();
        double avg = r.Boots.Average(b => b.Seconds);
        // Включение с «быстрым запуском» Windows не замеряет: тогда последний замер старше последнего включения.
        bool stale = r.LastBoot > DateTime.MinValue && (r.LastBoot - last.At).TotalDays >= 1;
        if (stale)
        {
            BootCaption.Text = L.F("последний замер — {0:d MMMM}: рабочий стол через {1:0} с, догрузка программ — ещё {2:0} с", last.At, last.MainSeconds, last.PostSeconds);
            BootNote.Text = L.F("Последнее включение ({0:d MMMM, HH:mm}) прошло через «быстрый запуск», а такие загрузки Windows не замеряет.", r.LastBoot)
                            + " " + L.T("Свежая цифра появится после перезагрузки (Пуск → Перезагрузка).")
                            + (r.Slow.Count > 0 ? " " + L.T("Список ниже относится к последней замеренной загрузке.") : "");
            return;
        }
        BootNote.Text = r.Slow.Count > 0
            ? L.F("Windows отметила, кто затянул последнюю загрузку. Среднее за {0} — {1:0} с.", Fmt.Plural(r.Boots.Count, "замер", "замера", "замеров"), avg)
            : L.F("Windows не отметила ничего, что затягивало загрузку. Среднее за {0} — {1:0} с. На графике — замеры по порядку, последний справа.", Fmt.Plural(r.Boots.Count, "замер", "замера", "замеров"), avg);
    }
}
