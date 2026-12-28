using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using GTAOptimazer.Panels;
using GTAOptimazer.Services;

namespace GTAOptimazer;

public partial class MainWindow
{
    // У окна настоящие шаблоны, прокрутка и обработчики. Только граница с оборудованием заменена.
    private sealed class TestDisplayPanel : DisplayPanel
    {
        internal readonly ScreenInfo Main = new()
        {
            Key = "one", Number = 1, Model = "Тестовый монитор", Primary = true, Width = 2560, Height = 1440,
            NativeWidth = 2560, NativeHeight = 1440, Hz = 164.999, ModeHz = 165, Rates = [59, 60, 100, 120, 144, 165],
            HdrKnown = true, HdrSupported = true, Connection = "DisplayPort", Bits = 8
        };
        internal readonly ScreenInfo Second = new()
        {
            Key = "two", Number = 2, Model = "Второй монитор", Width = 1920, Height = 1080,
            Hz = 60, ModeHz = 60, Rates = [60, 120, 144], Connection = "HDMI", Bits = 8
        };
        internal readonly VrrInfo Settings = new() { Nvidia = true, GsyncMode = -1, WindowsVrr = true, WindowedOptimizations = true };
        internal bool Two, Fail;
        internal string Vendor = "NVIDIA", App = "";
        internal int Writes;
        private readonly Dictionary<string, int> backups = new();
        private DisplayPending change;

        internal override DisplayPending Pending => change;
        internal override Snapshot ReadDisplay() => new(Two ? [Main, Second] : [Main], Settings, Vendor, App, backups.Keys.ToHashSet());
        private ScreenInfo MonitorFor(string key) => key switch { "one" => Main, "two" => Second, _ => throw new ArgumentException(key) };

        internal override (bool, string) SetRate(RateChoice rate)
        {
            Writes++;
            var monitor = MonitorFor(rate.Key);
            if (Fail || !monitor.Rates.Contains(rate.Hz)) return (false, "Драйвер отклонил частоту.");
            if (monitor.ModeHz == rate.Hz) return (true, "Режим уже включён.");
            backups.TryAdd(rate.Key, monitor.ModeHz);
            change = new() { Key = rate.Key, Title = monitor.Title, FromHz = monitor.ModeHz, ToHz = rate.Hz, Deadline = DateTime.Now.AddSeconds(15) };
            monitor.Hz = monitor.ModeHz = rate.Hz;
            return (true, "Подтвердите частоту.");
        }

        internal override (bool, string) FinishRate(bool keep)
        {
            Writes++;
            var monitor = MonitorFor(change.Key);
            if (!keep) monitor.Hz = monitor.ModeHz = change.FromHz;
            change = null;
            return (true, keep ? "Режим сохранён." : "Режим возвращён.");
        }

        internal override (bool, string) RestoreRate(string key)
        {
            Writes++;
            var monitor = MonitorFor(key);
            monitor.Hz = monitor.ModeHz = backups[key];
            backups.Remove(key);
            return (true, "Восстановлено.");
        }

        internal override (bool, string) SetSync(SyncChoice choice)
        {
            Writes++;
            if (Fail) return (false, "Драйвер отклонил настройку.");
            bool? enabled = choice.Mode == null ? null : choice.Mode == 1;
            switch (choice.Option)
            {
                case SyncOption.Gsync: Settings.GsyncMode = choice.Mode ?? -1; break;
                case SyncOption.WindowsVrr: Settings.WindowsVrr = enabled; break;
                case SyncOption.Windowed: Settings.WindowedOptimizations = enabled; break;
            }
            return (true, "Настройка сохранена.");
        }
    }

    private void CheckDisplayControls(TestDisplayPanel panel, Action<string, bool> check, Action<string, int, int> render,
        Action layout, Action<string> game, Func<int> actions)
    {
        void Ready()
        {
            if (!WaitForUi(() => actions() == 0 && panel.RefreshScreens.IsEnabled)) throw new TimeoutException("Монитор");
            layout();
        }
        void Scroll(double offset)
        {
            double target = Math.Clamp(offset, 0, SysScroll.ScrollableHeight);
            SysScroll.ScrollToVerticalOffset(target);
            // ScrollViewer выполняет команду в LayoutUpdated. У тестового окна нет обычного цикла отрисовки.
            for (int i = 0; i < 5; i++)
            {
                layout();
                Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                if (Math.Abs(SysScroll.VerticalOffset - target) < 1) break;
            }
            layout();
        }
        bool Hit(ButtonBase button)
        {
            // Сначала проверяем, что указатель попадает именно в кнопку, в том числе в прокрученной области.
            double y = button.TranslatePoint(new Point(), SysScroll).Y;
            Scroll(SysScroll.VerticalOffset + y - SysScroll.ViewportHeight / 2);
            var root = (FrameworkElement)Content;
            var point = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), root);
            // Сырой HitTest WPF находит даже свёрнутое меню обновлений от предыдущего кадра.
            // Как и ввод мыши, пропускаем скрытые ветви и элементы с IsHitTestVisible=false.
            DependencyObject hit = null;
            VisualTreeHelper.HitTest(root,
                element => element is UIElement ui && (ui.Visibility != Visibility.Visible || !ui.IsHitTestVisible)
                    ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue,
                result => { hit = result.VisualHit; return HitTestResultBehavior.Stop; }, new PointHitTestParameters(point));
            bool ok = button.IsEnabled && button.IsHitTestVisible && button.ActualWidth > 10 && button.ActualHeight > 10 &&
                hit != null && (hit == button || button.IsAncestorOf(hit));
            if (!ok) check($"Монитор · {button.Content}, центр {point}, элемент {hit?.GetType().Name}, прокрутка {SysScroll.VerticalOffset}, доступна {button.IsEnabled}", false);
            return ok;
        }
        void Invoke(Button button, string name)
        {
            check("Монитор · область нажатия · " + name, Hit(button));
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            Ready();
        }
        Button[] Rates() => Find<Button>(panel.Screens).Where(b => b.DataContext is DisplayPanel.RateChoice).ToArray();
        Button Rate(int hz, int screen = 1) => Rates().Single(b => b.DataContext is DisplayPanel.RateChoice c && c.Screen == screen && c.Hz == hz);
        Button Sync(ItemsControl group, int? mode) => Find<Button>(group).Single(b => b.DataContext is DisplayPanel.SyncChoice c && c.Mode == mode);
        panel.Shown();
        Ready();
        Scroll(0);
        render("display-rates", 1000, 640);
        check("Монитор · на максимуме видны все частоты, включая понижение",
            Rates().Length == 6 && Rates().All(Hit) && Rate(165).DataContext is DisplayPanel.RateChoice { Active: true });
        check("Монитор · доступны слежение за частотой и обе кнопки проверки пикселей", Hit(panel.Watch) &&
            Hit(panel.PixelTest) && Hit(panel.PixelFix));

        game("GTA V");
        Invoke(Rate(144), "частота во время игры");
        check("Монитор · блокировка частоты называет игру", GameNoticeHeading.Text.Contains("GTA V") &&
            GameNoticeReason.Text.Contains("Частота") && panel.Writes == 0);
        DismissGameNotice(null, null);
        Invoke(Sync(panel.VrrModes, 0), "синхронизация во время игры");
        check("Монитор · блокировка синхронизации называет игру", GameNoticeHeading.Text.Contains("GTA V") &&
            GameNoticeReason.Text.Contains("Синхронизация") && panel.Writes == 0);
        DismissGameNotice(null, null);
        game(null);
        Invoke(Rate(144), "165 → 144 Гц");
        check("Монитор · запрос подтверждения блокирует остальные изменения", panel.Pending is { FromHz: 165, ToHz: 144 } &&
            panel.PendingBox.Visibility == Visibility.Visible && !Rate(120).IsEnabled && !Sync(panel.VrrModes, 0).IsEnabled);
        Invoke(panel.BtnReject, "отменить");
        check("Монитор · отмена вернула прежний режим", panel.Main.ModeHz == 165 && panel.Pending == null);
        Invoke(Rate(120), "165 → 120 Гц");
        Invoke(panel.BtnKeep, "оставить");
        check("Монитор · режим подтверждён и выделен", panel.Pending == null && Rate(120).DataContext is DisplayPanel.RateChoice { Active: true });
        Invoke(Find<Button>(panel.Screens).Single(b => b.Tag is DisplayPanel.ScreenRow), "вернуть как было");
        check("Монитор · восстановлен исходный режим", panel.Main.ModeHz == 165);
        foreach (int hz in new[] { 59, 60, 165 })
        {
            Invoke(Rate(hz), $"выбрать {hz} Гц");
            check($"Монитор · кнопка {hz} Гц передала точный режим", panel.Pending?.ToHz == hz && panel.Main.ModeHz == hz);
            Invoke(panel.BtnKeep, $"подтвердить {hz} Гц");
        }
        panel.Fail = true;
        Invoke(Rate(100), "отказ драйвера");
        check("Монитор · ошибка видна после обновления", panel.Result.Text.Contains("отклонил") && panel.Pending == null && panel.Main.ModeHz == 165);
        panel.Fail = false;
        panel.Two = true;
        Invoke(panel.RefreshScreens, "перечитать экраны");
        Invoke(Rate(144, 2), "144 Гц на втором мониторе");
        check("Монитор · у второго экрана свой ключ и список", panel.Pending?.Key == "two" && panel.Second.ModeHz == 144 &&
            panel.Main.ModeHz == 165 && Rates().Length == 9);
        Invoke(panel.BtnReject, "отмена на втором экране");
        panel.Two = false;
        Invoke(panel.RefreshScreens, "отключение второго экрана");
        foreach (var group in new[] { panel.GsyncModes, panel.VrrModes, panel.WindowedModes })
        {
            int?[] modes = group == panel.GsyncModes ? [0, 1, 2, null] : [0, 1, null];
            foreach (int? mode in modes)
            {
                var button = Sync(group, mode);
                int previous = panel.Writes;
                string label = group.Name + " · " + button.Content;
                Invoke(button, label);
                check("Монитор · одно изменение и повторное чтение · " + label, panel.Writes == previous + 1 &&
                    Sync(group, mode).DataContext is DisplayPanel.SyncChoice { Active: true });
            }
        }
        Scroll(SysScroll.VerticalOffset + panel.VrrGrid.TranslatePoint(new Point(), SysScroll).Y - 46);
        render("display-sync", 1000, 640);
        panel.Fail = true;
        Invoke(Sync(panel.GsyncModes, 2), "отказ G-SYNC");
        check("Монитор · отказ драйвера сохраняет старое выделение", panel.SyncResult.Text.Contains("отклонил") &&
            Sync(panel.GsyncModes, null).DataContext is DisplayPanel.SyncChoice { Active: true });
        panel.Fail = false;
        panel.Settings.Nvidia = false;
        panel.Vendor = "AMD";
        panel.App = @"C:\Test\RadeonSoftware.exe";
        Invoke(panel.RefreshScreens, "AMD");
        Invoke(panel.DriverSettings, "открыть AMD Software");
        check("Монитор · FreeSync открывает приложение драйвера", panel.GsyncModes.Visibility == Visibility.Collapsed &&
            GameLibrary.DryRun.Contains("explorer " + panel.App));
        panel.Vendor = "Intel";
        panel.App = "";
        Invoke(panel.RefreshScreens, "Intel");
        Invoke(panel.DriverSettings, "нет приложения драйвера");
        Invoke(panel.GraphicsSettings, "параметры графики Windows");
        Invoke(panel.DisplaySettings, "параметры экрана Windows");
        check("Монитор · доступна замена отсутствующей панели и переходы в Windows", panel.Watch.IsEnabled &&
            GameLibrary.DryRun.Count(x => x == "explorer ms-settings:display-advancedgraphics") >= 2 &&
            GameLibrary.DryRun.Contains("explorer ms-settings:display-advanced"));
        panel.Main.Rates = [];
        Invoke(panel.RefreshScreens, "нет списка частот");
        check("Монитор · без режимов остаётся переход в Windows", Rates().Length == 0 && Hit(panel.DisplaySettings));
        panel.BindControls(new PanelHost { Admin = false });
        check("Монитор · без прав остаётся объяснение и доступ к параметрам Windows", panel.AdminNote.Visibility == Visibility.Visible &&
            !panel.Screens.IsEnabled && !panel.VrrModes.IsEnabled && !panel.WindowedModes.IsEnabled && panel.GraphicsSettings.IsEnabled);
    }
}
