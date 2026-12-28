using System.Windows;
using System.Windows.Controls;
using GTAOptimazer.Services;

namespace GTAOptimazer.Panels;

/// <summary>
/// Состояние накопителей и результаты проверок Windows по каждому тому.
/// Исправление ошибок запускается отдельно и требует подтверждения.
/// </summary>
public sealed class DisksPanel : UserControl, ISystemPanel
{
    private PanelHost host;
    private readonly StackPanel root = new();
    private readonly TextBlock verdict = new() { Text = L.T("Читаем список томов…") };
    private readonly StatusPill pill = new() { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly StackPanel cards = new();
    private readonly Callout admin = new() { Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    private List<PhysDisk> phys = new();
    private readonly HashSet<string> busy = new();
    private readonly Dictionary<string, string> said = new();

    public DisksPanel()
    {
        var summary = new StackPanel();
        var top = new DockPanel();
        DockPanel.SetDock(pill, Dock.Right);
        top.Children.Add(pill);
        verdict.SetResourceReference(StyleProperty, "SystemValue");
        top.Children.Add(verdict);
        summary.Children.Add(top);
        var hint = new TextBlock
        {
            Text = L.T("Проверка средствами Windows занимает около 1–10 минут. Во время игры она недоступна. Исправление ошибок запускается отдельно."),
            Margin = new Thickness(0, 5, 0, 0)
        };
        hint.SetResourceReference(StyleProperty, "SystemHint");
        summary.Children.Add(hint);
        var banner = new Border { Child = summary };
        banner.SetResourceReference(StyleProperty, "SystemSummary");
        root.Children.Add(banner);
        admin.Text = L.T("Для проверки и исправления ошибок нужны права администратора.");
        root.Children.Add(admin);
        root.Children.Add(cards);
        root.Children.Add(new Callout
        {
            Kind = PkKind.Warn, Margin = new Thickness(0, 16, 0, 0),
            Title = L.T("Перед исправлением ошибок"),
            Text = L.F("Скопируйте важные данные на другой диск. Проверка файловой системы не устранит физический износ. На системном томе {0} Windows исправит ошибки при следующей перезагрузке. Когда перезагрузить ПК, решаете вы.", DiskCheck.SystemLetter + ":")
        });
        Content = root;
    }

    public void Attach(PanelHost h)
    {
        host = h;
        admin.Visibility = h.Admin ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Shown()
    {
        if (host == null) return;
        Fill();
        Task.Run(Metrics.QueryDisks).ContinueWith(t => host.Ui(() => { phys = t.IsCompletedSuccessfully ? t.Result : new(); Fill(); }));
    }

    internal void Fill()
    {
        cards.Children.Clear();
        var vols = DiskCheck.Volumes();
        int bad = 0, checkedCount = 0;
        foreach (var v in vols)
        {
            string l = v.Name[..1].ToUpperInvariant();
            var last = DiskCheck.Last(host.Settings, l);
            var pd = phys.FirstOrDefault(p => p.Letters.Any(x => x.Equals(l, StringComparison.OrdinalIgnoreCase)));
            bool fsBad = last?.State is DiskCheck.State.SpotFix or DiskCheck.State.FullRepair;
            bool wearBad = pd != null && pd.Bad;
            if (fsBad || wearBad) bad++;
            if (last?.State == DiskCheck.State.Fine && last.Note != "boot") checkedCount++;
            cards.Children.Add(Card(v, l, last, pd, fsBad, wearBad));
        }
        verdict.Text = vols.Count == 0 ? L.T("Нет доступных томов NTFS или ReFS")
            : L.F("Доступно для проверки — {0}", Fmt.Plural(vols.Count, "том", "тома", "томов"));
        (pill.Text, pill.Kind) = bad > 0
            ? (L.F("Требуют внимания · {0}", bad), PkKind.Warn)
            : checkedCount == vols.Count ? (L.T("Ошибок не найдено"), PkKind.Good)
            : (L.F("Проверено без ошибок · {0} из {1}", checkedCount, vols.Count), PkKind.Neutral);
        pill.Visibility = vols.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement Card(DriveInfo v, string l, DiskCheck.Result last, PhysDisk pd, bool fsBad, bool wearBad)
    {
        var col = new StackPanel();
        var head = new DockPanel();
        var letter = new TextBlock
        {
            Text = l + ":", FontSize = 17, FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        letter.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var tile = new Border
        {
            Child = letter, Width = 48, Height = 40, Margin = new Thickness(3, 0, 16, 0),
            CornerRadius = new CornerRadius(7), RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = new System.Windows.Media.SkewTransform(-10, 0)
        };
        tile.SetResourceReference(Border.BackgroundProperty, "RedTint");
        DockPanel.SetDock(tile, Dock.Left);
        bool isSys = l == DiskCheck.SystemLetter;
        string label = string.Join(" · ", new[] { pd?.Name ?? v.VolumeLabel, isSys ? L.T("Системный том") : (pd != null ? v.VolumeLabel : "") }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
        var title = new TextBlock
        {
            Text = label.Length > 0 ? label : L.F("Локальный диск {0}:", l), FontSize = 15, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = label
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Ink1");
        var status = new StatusPill { VerticalAlignment = VerticalAlignment.Center };
        (status.Text, status.Kind) = busy.Contains(l) ? (L.T("проверяю…"), PkKind.Accent)
            : last?.Note == "boot" ? (L.T("исправление при перезагрузке"), PkKind.Accent)
            : fsBad ? (L.F("найдены ошибки · {0:d MMMM}", last.At), PkKind.Warn)
            : wearBad ? (L.T("проверьте состояние диска"), PkKind.Warn)
            : last?.State == DiskCheck.State.ScanNeeded ? (L.T("повторите проверку"), PkKind.Warn)
            : last?.State == DiskCheck.State.Fine ? (L.F("ошибок нет · {0:d MMMM}", last.At), PkKind.Good)
            : last?.State == DiskCheck.State.Failed ? (L.T("проверка не удалась"), PkKind.Warn)
            : (L.T("ещё не проверялся"), PkKind.Neutral);
        DockPanel.SetDock(status, Dock.Right);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        info.Children.Add(title);
        try
        {
            long total = v.TotalSize, free = v.AvailableFreeSpace;
            info.Children.Add(Bits.Caption(L.F("{0} · Свободно {1} из {2}", v.DriveFormat, Fmt.Size(free), Fmt.Size(total))));
            if (total > 0)
            {
                double used = 1 - (double)free / total;
                info.Children.Add(new Meter { Value = used, Height = 5, Margin = new Thickness(0, 6, 0, 0),
                    Kind = DiskSpace.Level(free, total, isSys) is Severity.Bad or Severity.Warn ? PkKind.Warn : PkKind.Accent });
            }
        }
        catch (IOException) { info.Children.Add(Bits.Caption(L.T("Сведения о свободном месте недоступны."))); }
        head.Children.Add(tile); head.Children.Add(status); head.Children.Add(info);
        col.Children.Add(head);

        // Состояние диска и файловой системы
        var grid = new Grid { Margin = new Thickness(0, 0, 18, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(155) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        string health = pd == null ? L.T("Windows не сообщает")
            : pd.ReportsFailure ? L.F("диск сообщает о неисправности («{0}») — скопируйте важное", pd.Health)
            : pd.ReadErrors > 0 ? L.F("ошибки чтения: {0:0} — диск изнашивается", pd.ReadErrors)
            : pd.Wear >= 80 ? L.F("износ {0:0} % — ресурс почти исчерпан", pd.Wear)
            : pd.HealthKnown && pd.ReadErrors == 0 ? L.T("в порядке, ошибок чтения нет")
            : pd.HealthKnown ? L.T("в порядке по данным диска. Счётчик ошибок чтения недоступен") : L.T("Windows не сообщает");
        string fs = busy.Contains(l) ? L.T("проверяется — обычно 1–10 минут")
            : last == null ? L.T("ещё не проверялась")
            : last.Note == "boot" ? L.T("исправление назначено на следующую перезагрузку")
            : last.State switch
            {
                DiskCheck.State.Fine => L.F("{0}, ошибок нет", v.DriveFormat),
                DiskCheck.State.SpotFix or DiskCheck.State.FullRepair => L.T("найдены ошибки в записях о файлах"),
                DiskCheck.State.ScanNeeded => L.T("Windows просит проверить ещё раз"),
                DiskCheck.State.Failed => L.F("проверка не удалась: {0}", last.Note),
                _ => L.T("итог неизвестен"),
            };
        Row(grid, 0, L.T("Состояние диска"), health, wearBad);
        Row(grid, 1, L.T("Файловая система"), fs, fsBad);
        var detail = new DockPanel();
        col.Children.Add(new Border
        {
            Child = detail, BorderBrush = SysLook.Res(this, "Line"), BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 15, 0, 0), Padding = new Thickness(0, 12, 0, 0)
        });

        if (fsBad || wearBad)
        {
            string why = (fsBad ? (isSys ? L.T("Записи файловой системы Windows исправит при следующей перезагрузке, до входа в систему.")
                                         : L.F("Записи файловой системы Windows исправит сама: пока идёт исправление, диск {0} будет недоступен 5–20 минут — закройте игры и программы с него.", l + ":")) : "")
                         + (wearBad ? (fsBad ? " " : "") + L.T("Износ так не исправить: скопируйте важное с этого диска.") : "");
            var w = Bits.Body(why, 13.5); w.Margin = new Thickness(0, 10, 0, 0); w.MaxWidth = 860;
            col.Children.Add(w);
        }
        if (said.TryGetValue(l, out var msg)) { var m = Bits.Body(msg, 13.5); m.Margin = new Thickness(0, 10, 0, 0); col.Children.Add(m); }

        var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 280 };
        DockPanel.SetDock(buttons, Dock.Right);
        if (fsBad && last.Note != "boot")
        {
            var fix = Bits.Button(isSys ? L.T("Исправить при перезагрузке") : L.T("Исправить ошибки"), primary: true);
            fix.Margin = new Thickness(0, 0, 0, 6);
            System.Windows.Automation.AutomationProperties.SetName(fix, L.F("{0} · диск {1}:", fix.Content, l));
            fix.IsEnabled = host.Admin && !busy.Contains(l);
            fix.Click += (_, _) => Repair(l, isSys, last.State);
            buttons.Children.Add(fix);
        }
        var scan = Bits.Button(last == null ? L.T("Проверить") : L.T("Проверить ещё раз"));
        scan.Margin = new Thickness(0);
        System.Windows.Automation.AutomationProperties.SetName(scan, L.F("{0} · диск {1}:", scan.Content, l));
        scan.IsEnabled = host.Admin && !busy.Contains(l);
        scan.Click += (_, _) => Scan(l);
        buttons.Children.Add(scan);
        detail.Children.Add(buttons);
        detail.Children.Add(grid);

        var card = Bits.CardBox(col, new Thickness(20, 16, 20, 16));
        card.Margin = new Thickness(0, 12, 0, 0);
        if (fsBad || wearBad) card.SetResourceReference(Border.BorderBrushProperty, "Warn");
        return card;
    }

    private static void Row(Grid g, int r, string name, string value, bool warn)
    {
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var a = Bits.Body(name, 13.5); a.SetResourceReference(TextBlock.ForegroundProperty, "Ink3"); a.Margin = new Thickness(0, 3, 0, 3);
        var b = Bits.Body(value, 13.5); b.Margin = new Thickness(0, 3, 0, 3);
        if (warn) b.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        Grid.SetRow(a, r); Grid.SetRow(b, r); Grid.SetColumn(b, 1);
        g.Children.Add(a); g.Children.Add(b);
    }

    private void Scan(string l)
    {
        if (host.BlockedByGame($"Проверка диска {l} не началась. Она может замедлить загрузку игры. Закройте игру и повторите проверку.") is { } blocked)
        {
            said[l] = blocked;
            Fill();
            return;
        }
        busy.Add(l); said.Remove(l); Fill();
        host.BeginBusy();
        Task.Run(() => DiskCheck.Scan(host.Settings, l)).ContinueWith(t => host.Ui(() =>
        {
            host.EndBusy();
            busy.Remove(l);
            if (!t.IsCompletedSuccessfully) said[l] = L.T("Проверка не запустилась.");
            Fill();
        }));
    }

    private void Repair(string l, bool isSys, DiskCheck.State found)
    {
        // Предупреждение и советы — перед любым исправлением (просьба 29.11.2026): решение и риск — за человеком.
        bool worn = phys.FirstOrDefault(p => p.Letters.Any(x => x.Equals(l, StringComparison.OrdinalIgnoreCase)))?.Bad == true;
        string text = L.T("Исправление выполняет сама Windows, но делается на ваш страх и риск: программа не отвечает за данные на диске.") + "\n\n"
            + L.T("Перед исправлением:") + "\n"
            + "• " + L.T("Скопируйте важные файлы с этого диска на другой диск или в облако.") + "\n"
            + (worn ? "• " + L.T("У этого диска есть ошибки чтения или износ: сначала обязательно сделайте копию — длительная нагрузка может усугубить проблему.") + "\n" : "")
            + (isSys ? "• " + L.T("Исправление пройдёт при следующей перезагрузке, до входа в Windows. Не выключайте компьютер, пока оно идёт.") + "\n"
                     : "• " + L.F("Закройте игры и программы, которые работают с диска {0}: на 5–20 минут он будет недоступен.", l + ":") + "\n"
                       + "• " + L.T("Не выключайте компьютер, пока идёт исправление.") + "\n")
            + "• " + L.T("Файлы, записи о которых испорчены, Windows может переложить в папку found.000 в корне диска.") + "\n\n"
            + L.T("Начать?");
        if (MessageBox.Show(Window.GetWindow(this), text, L.T("Исправление диска"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        busy.Add(l); said.Remove(l); Fill();
        host.BeginBusy();
        Task.Run(() => DiskCheck.Repair(host.Settings, l, found)).ContinueWith(t => host.Ui(() =>
        {
            host.EndBusy();
            busy.Remove(l);
            said[l] = t.IsCompletedSuccessfully ? t.Result.Text : L.T("Исправление не запустилось.");
            Fill();
        }));
    }
}
