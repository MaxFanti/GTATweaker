using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using GTAOptimazer.Panels;
using GTAOptimazer.Services;

namespace GTAOptimazer;

public partial class MainWindow
{
    // Проверяем реальные шаблоны, маршруты Click и привязки WPF в изолированной папке.
    // Данные оборудования подставные. Не запускаем Shown(), службы и изменение Windows.
    private sealed class TestPowerPanel : PowerPanel
    {
        internal readonly PowerScheme First = new() { Guid = PowerAuto.BalancedGuid, Name = "Сбалансированная", Active = true, Mark = "включена" };
        internal readonly PowerScheme Second = new() { Guid = Guid.NewGuid().ToString(), Name = "Моя схема", Hint = "Пользовательская схема Windows" };
        internal string Selected;
        internal int Calls;
        protected override string ActivateScheme(string guid)
        {
            Calls++;
            Selected = guid;
            First.Active = guid == First.Guid;
            Second.Active = guid == Second.Guid;
            First.Mark = First.Active ? "включена" : "";
            Second.Mark = Second.Active ? "включена" : "";
            return "Схема включена.";
        }
        protected override PowerState Load(AppSettings settings) => new()
        {
            Active = First.Active ? First : Second, Schemes = [First, Second],
            HasBalanced = true, BalancedName = First.Name, MaxName = "Максимальная производительность"
        };
        internal void Populate() => Show(Load(null));
    }

    private sealed class TestUpdatesPanel : UpdatesPanel
    {
        protected override UpdateState Load(AppSettings settings) => new()
        {
            Guard = settings.GetBool("updates.guard"), NoReboot = settings.GetBool("updates.noreboot")
        };
    }

    private static bool WaitForUi(Func<bool> ready)
    {
        if (ready()) return true;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        long end = Environment.TickCount64 + 4000;
        timer.Tick += (_, _) => { if (ready() || Environment.TickCount64 >= end) frame.Continue = false; };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        return ready();
    }

    private void CheckSystemControls(Action<string, bool> check, Action<string, int, int> render)
    {
        static void Click(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));
        static void Toggle(CheckBox b)
        {
            b.SetCurrentValue(ToggleButton.IsCheckedProperty, b.IsChecked != true);
            Click(b);
        }
        void Layout()
        {
            var root = (FrameworkElement)Content;
            var size = new Size(1000, 640);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
        }

        string game = null, link = null;
        int actions = 0;
        var host = new PanelHost
        {
            Admin = true, Ui = OnUi, Open = value => link = value, ShowGameNotice = ShowGameNotice,
            DetectedGame = () => game, BeginBusy = () => actions++, EndBusy = () => actions--,
            InstalledGames = () => [new GameEntry { Title = "GTA V" }]
        };
        var saved = GameLibrary.DryRun;
        GameLibrary.DryRun = [];
        try
        {
            var entries = Find<Button>(SystemGroups).Where(b => b.DataContext is SystemSection).ToArray();
            check("Система · все 16 кнопок каталога доступны", entries.Length == 16 &&
                entries.All(b => b.IsEnabled && b.IsHitTestVisible && b.ActualHeight >= 29));
            foreach (var entry in entries)
            {
                var section = (SystemSection)entry.DataContext;
                var content = section.Create();
                if (content is PowerPanel) content = new TestPowerPanel();
                if (content is UpdatesPanel) content = new TestUpdatesPanel();
                // Только корневой элемент получает Shown, поэтому оборачиваем панель.
                section.View = new Border { Child = content };
                Click(entry);
                Motion.Snap(SysHost, OpacityProperty, 1);
                Motion.Snap(SysHost.RenderTransform, TranslateTransform.YProperty, 0);
                switch (content)
                {
                    case FansPanel fans: fans.BindControls(host); break;
                    case DisplayPanel display: display.BindControls(host); break;
                    case ISystemPanel panel: panel.Attach(host); break;
                }
                Layout();
                check($"Система · открывается «{section.Title}»", currentSystem == section && SysHost.Content == section.View &&
                    SystemPeers.SelectedItem == section && content.ActualWidth > 500 && content.ActualHeight > 0);
                switch (content)
                {
                    case TestPowerPanel power:
                        power.Populate();
                        Layout();
                        SysScroll.ScrollToEnd();
                        render("power", 1000, 640);
                        var tiles = Find<Button>(power.SchemeList).ToArray();
                        var tile = tiles.Single(b => b.DataContext is PowerPanel.SchemeVm vm && vm.Guid == power.Second.Guid);
                        var hit = VisualTreeHelper.HitTest(tile, new Point(tile.ActualWidth / 2, tile.ActualHeight / 2));
                        check("Питание · вся плитка принимает нажатия и доступна с клавиатуры",
                            tiles.Length == 2 && tiles.All(b => b.IsEnabled && b.Focusable && b.IsHitTestVisible && b.ActualWidth > 100) && hit != null);
                        game = "Grand Theft Auto V";
                        Click(tile);
                        render("game-notice", 1000, 640);
                        check("Питание · видны название игры и причина, переключения не было",
                            GameNoticeBox.Visibility == Visibility.Visible && GameNoticeHeading.Text.Contains(game) &&
                            GameNoticeReason.Text.Contains("Схема") && GameNoticeReason.Text.Contains("Закройте") && power.Calls == 0);
                        Click(Find<Button>(GameNoticeBox).Single());
                        check("Уведомление закрывается", GameNoticeBox.Visibility == Visibility.Collapsed);
                        game = null;
                        Click(tile);
                        Click(tile);
                        check("Питание · после выхода из игры отправляется ровно одна команда с выбранным GUID",
                            WaitForUi(() => power.SchemeList.IsEnabled && actions == 0) && power.Calls == 1 &&
                            power.Selected == power.Second.Guid && power.State.Text == power.Second.Name);
                        break;
                    case MemoryPanel memory:
                        Toggle(memory.TrimToggle);
                        Toggle(memory.AutoToggle);
                        var threshold = memory.ThresholdChoice.Children.OfType<RadioButton>().First(b => b.IsChecked != true);
                        threshold.IsChecked = true;
                        check("Память · переключатели и порог сохраняются", host.Settings.GetBool(MemoryBoost.KTrim) &&
                            host.Settings.GetBool(MemoryBoost.KAuto) && MemoryBoost.Threshold(host.Settings) == (int)threshold.Tag &&
                            memory.ExcludeBlock.Visibility == Visibility.Visible);
                        break;
                    case ScenariosPanel scenarios:
                        scenarios.Load();
                        Layout();
                        var switches = Find<CheckBox>(scenarios).ToArray();
                        Toggle(switches[2]);
                        check("Сценарии · без второго экрана остальные настройки доступны",
                            !switches[0].IsEnabled && switches[1].IsEnabled && switches[2].IsEnabled && host.Settings.GetBool(GameScenario.AwakeKey));
                        break;
                    case TestUpdatesPanel updates:
                        updates.Show(new() { HoursPolicy = true });
                        check("Обновления · учитывается политика Windows", updates.GuardToggle.IsEnabled && !updates.NoRebootToggle.IsEnabled);
                        updates.Show(new());
                        Toggle(updates.GuardToggle);
                        Toggle(updates.NoRebootToggle);
                        check("Обновления · оба правила сохраняются", host.Settings.GetBool("updates.guard") && host.Settings.GetBool("updates.noreboot"));
                        break;
                    case DisplayPanel display:
                        Click(display.GraphicsSettings);
                        check("Монитор · наблюдение за частотой и переход в параметры графики",
                            display.Watch.IsEnabled && GameLibrary.DryRun.Contains("explorer ms-settings:display-advancedgraphics"));
                        break;
                    case NvidiaPanel nv:
                        var row = new NvRow { Title = "Настройка", Writes = [(1u, 1u)] };
                        nv.Show(new NvState { Available = true, Targets = [new() { Title = "Общий", Global = true, Rows = [row] }] }, null);
                        Layout();
                        Toggle(Find<CheckBox>(nv.Rows).Single());
                        check("Видеокарта · отметка рекомендации включает применение", row.Selected && nv.BtnApply.IsEnabled && !nv.BtnRestore.IsEnabled);
                        break;
                    case FansPanel fans:
                        Click(fans.ModeFixed);
                        double before = fans.FixedValue.Value;
                        Click(fans.FixedUp);
                        check("Вентиляторы · изменение скорости остаётся черновиком", fans.FixedBlock.IsEnabled &&
                            fans.FixedValue.Value == before + 5 && fans.BtnApply.IsEnabled);
                        break;
                    case GpuDriverPanel gpu:
                        Click(gpu.BtnVersions);
                        check("Сбои драйвера · переход к проверке версий", link == "sys:Драйверы");
                        break;
                    case InputPanel input:
                        Click(input.MouseSettings);
                        game = "GTA V";
                        Click(input.BtnMeasure);
                        check("Ввод · отдельные кнопки параметров и замера", GameLibrary.DryRun.Contains("explorer ms-settings:mousetouchpad") &&
                            input.WinLock.IsEnabled && GameNoticeHeading.Text.Contains(game) && GameNoticeReason.Text.Contains("мышь"));
                        game = null;
                        DismissGameNotice(null, null);
                        break;
                    case SoundPanel sound:
                        sound.Render([new() { Id = "a", Name = "Наушники", IsDefault = true, Enhancements = SysFxState.On },
                            new() { Id = "b", Name = "Колонки" }], null, ["a"], [], [], false);
                        Layout();
                        sound.KeyBox.SelectedIndex = 0;
                        check("Звук · выбор клавиши, устройства и улучшений", sound.KeyBox.IsEnabled && sound.KeyBox.SelectedIndex == 0 &&
                            sound.BtnFxApply.IsEnabled && Find<Button>(sound.OutputList).Any(b => b.IsEnabled && b.Visibility == Visibility.Visible));
                        break;
                    case DriversPanel drivers:
                        Toggle(drivers.AutoToggle);
                        check("Драйверы · включение автопроверки", DriverCheck.Auto(host.Settings));
                        break;
                    case DisksPanel disks:
                        disks.Fill();
                        Layout();
                        var scans = Find<Button>(disks).ToArray();
                        check("Диски · кнопки доступных томов", scans.Length == DiskCheck.Volumes().Count &&
                            scans.All(b => b.IsEnabled && b.IsHitTestVisible && b.ActualHeight > 0));
                        if (scans.Length > 0)
                        {
                            game = "GTA V";
                            Click(scans[0]);
                            check("Диски · блокировка проверки во время игры", GameNoticeHeading.Text.Contains(game) &&
                                GameNoticeReason.Text.Contains("диска") && actions == 0);
                            game = null;
                            DismissGameNotice(null, null);
                        }
                        break;
                    case VisualPanel visual:
                        visual.Show(new bool[VisualFx.Effects.Count], true);
                        Click(visual.ProfilePretty);
                        check("Оформление · выбор профиля активирует применение", visual.BtnApply.IsEnabled && visual.BtnRestore.IsEnabled);
                        game = "GTA V";
                        Click(visual.BtnApply);
                        check("Оформление · игра блокирует применение", GameNoticeReason.Text.Contains("Оформление не изменено"));
                        Click(visual.BtnRestore);
                        check("Оформление · повторное нажатие обновляет причину", GameNoticeReason.Text.Contains("не восстановлено"));
                        game = null;
                        DismissGameNotice(null, null);
                        break;
                    case PagefilePanel file:
                        file.Show(new() { Loaded = true, Advice = new() { Plan = new() } });
                        check("Подкачка · применение рекомендации без несуществующей копии", file.BtnApply.IsEnabled && !file.BtnRestore.IsEnabled);
                        file.Show(new() { Loaded = true, Backup = new() });
                        check("Подкачка · возврат только при наличии копии", !file.BtnApply.IsEnabled && file.BtnRestore.IsEnabled);
                        break;
                    case ProgramsPanel programs:
                        programs.ViewGames.IsChecked = true;
                        Click(programs.BtnSettings);
                        check("Программы · выбор игр и переход в Windows", host.Settings.Get("programs.view") == "games" &&
                            programs.BehaviorToggle.IsEnabled && programs.DiskToggle.IsEnabled && GameLibrary.DryRun.Contains("explorer ms-settings:appsfeatures"));
                        break;
                    default:
                        check("Автозагрузка · открывается встроенная панель", content == StartupBody);
                        CheckStartupSwitch(check, Layout);
                        break;
                }
                Click(AllSystem);
                section.View = null;
                Layout();
            }
            game = "Counter-Strike 2";
            var network = new NetDiagPanel();
            network.Attach(host);
            foreach (var (button, action) in new[] { (network.BtnLoad, "пинга"), (network.BtnTraceInet, "маршрута"), (network.BtnDns, "DNS") })
            {
                Click(button);
                check($"Сеть · название игры при проверке {action}", GameNoticeBox.Visibility == Visibility.Visible &&
                    GameNoticeHeading.Text.Contains(game) && GameNoticeReason.Text.Contains(action) && actions == 0);
                DismissGameNotice(null, null);
            }
        }
        finally { GameLibrary.DryRun = saved; }
    }

    private void CheckStartupSwitch(Action<string, bool> check, Action layout)
    {
        bool on = false, writable = false, consent = false, copied = false;
        int changes = 0, prompts = 0;
        var model = new SelfAutostart(() => new()
        {
            Exists = on, PointsHere = on && !writable, Ours = on, CanCopy = writable,
            Blocked = writable ? "Нужна защищённая папка" : null, UsesProtectedCopy = on && copied, Command = Installer.StartupCopyPath
        }, (want, copy) => { on = want; copied = copy; changes++; return null; }, () => { prompts++; return consent; });
        model.Attach(StartupSelf);
        model.Refresh();
        layout();
        var toggle = Find<CheckBox>(StartupSelf).Single();
        check("Автозагрузка · первое чтение разрешает включение", WaitForUi(() => !model.Busy) &&
            toggle.IsEnabled && toggle.IsChecked == false && changes == 0);
        Find<Button>(StartupSelf).Single().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check("Автозагрузка · щелчок по подписи включает задачу один раз", WaitForUi(() => !model.Busy) &&
            toggle.IsChecked == true && changes == 1 && model.On);
        toggle.IsChecked = false;
        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check("Автозагрузка · переключатель выключает задачу один раз", WaitForUi(() => !model.Busy) &&
            !model.On && toggle.IsEnabled && toggle.IsChecked == false && changes == 2 && prompts == 0);
        writable = true;
        model.Refresh();
        check("Автозагрузка · из Загрузок можно запросить копию", WaitForUi(() => !model.Busy) && toggle.IsEnabled);
        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check("Автозагрузка · отмена не меняет задачу и сбрасывает переключатель",
            !model.Busy && !model.On && toggle.IsChecked == false && changes == 2 && prompts == 1);
        consent = true;
        model.Switch();
        check("Автозагрузка · только после подтверждения создаётся защищённая копия",
            WaitForUi(() => !model.Busy) && model.On && copied && model.Hint.Contains(Installer.StartupCopyPath) && prompts == 2 && changes == 3);
        model.Switch();
        check("Автозагрузка · выключение не требует повторного копирования",
            WaitForUi(() => !model.Busy) && !model.On && !copied && prompts == 2 && changes == 4);
    }
}
