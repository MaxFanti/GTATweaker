using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using GTAOptimazer.Panels;
using GTAOptimazer.Services;

namespace GTAOptimazer;

internal static class DesktopChecks
{
    public static string SelfTest()
    {
        string previous = Environment.GetEnvironmentVariable("GTAOPTIMAZER_DATA");
        var isolated = Directory.CreateTempSubdirectory("GTATweaker-ui-settings-");
        try
        {
            Environment.SetEnvironmentVariable("GTAOPTIMAZER_DATA", isolated.FullName);
            return MainWindow.CheckLayout();
        }
        finally
        {
            Environment.SetEnvironmentVariable("GTAOPTIMAZER_DATA", previous);
            isolated.Delete(recursive: true);
        }
    }
}

public partial class MainWindow
{
    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (var n = 0; n < VisualTreeHelper.GetChildrenCount(root); n++)
            foreach (var item in Find<T>(VisualTreeHelper.GetChild(root, n))) yield return item;
    }

    // --feature-test DesktopChecks. Все данные, включая «железо» на иллюстрациях, заданы здесь.
    internal static string CheckLayout()
    {
        var lines = new List<string>();
        void Check(string title, bool ok) => lines.Add((ok ? "OK    " : "FAIL  ") + title);
        var directory = Directory.CreateTempSubdirectory("GTATweaker-ui-");
        var window = new MainWindow(layoutOnly: true);
        var editor = window.GraphicsEditor;
        var files = new GtaTargets(Path.Combine(directory.FullName, "Documents"), Path.Combine(directory.FullName, "Roaming"));
        string path = files.Legacy.FileName;
        string majestic = files.Majestic.FileName;
        string images = Environment.GetEnvironmentVariable("GTATWEAKER_PREVIEWS");
        void Render(string name, int width, int height, Window dialog = null)
        {
            var root = (FrameworkElement)(dialog ?? window).Content;
            var size = new Size(width, height);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            if (string.IsNullOrEmpty(images)) return;
            Directory.CreateDirectory(images);
            var pixels = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            pixels.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            using var output = new FileStream(Path.Combine(images, name + ".png"), FileMode.CreateNew);
            encoder.Save(output);
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Directory.CreateDirectory(Path.GetDirectoryName(majestic));
            bool restoreRequested = false;
            int applyRequests = 0;
            GtaTarget Reopen() => files.Initial(AppSettings.Load().Get(GraphicsTargetKey));
            GtaProfile requested = null;
            window.InitComponents();
            window.compItems[0].Model = "Ryzen 5 5600";
            window.compItems[1].Model = "9,3 из 16 ГБ";
            window.UpdateGpuRows([new GpuSample { Name = "GeForce RTX 4060", Load = 7 }]);
            for (int n = 0; n < 24; n++)
            {
                window.CpuTrace.Push(22 + n % 6 * 3 + 9 * Math.Sin(n));
                window.gpuRows[0].Trace.Push(7 + n % 7 + 4 * Math.Cos(n));
                window.RamTrace.Push(56 + 2 * Math.Sin(n / 2.0));
            }
            window.CpuPercent.Text = "29%";
            window.RamPercent.Text = "58%";
            window.UpdateSheetNo();
            var graphics = new XElement("graphics", GtaProfile.Options.Select(o =>
                new XElement(o.Key, new XAttribute("value", o.Values[Math.Max(0, o.Presets[2])]))));
            var video = new XElement("video", new XElement("ScreenWidth", new XAttribute("value", 1920)),
                new XElement("ScreenHeight", new XAttribute("value", 1080)),
                new XElement("AspectRatio", new XAttribute("value", 0)));
            new XDocument(new XElement("Settings", graphics, video)).Save(path);
            byte[] initial = File.ReadAllBytes(path);
            File.Copy(path, GtaProfile.Backup(path));
            window.BindEditor((undo, profile) =>
            {
                if (undo) restoreRequested = true;
                else { applyRequests++; requested = profile; }
            }, files);
            editor.UpdateAdapter("GeForce RTX 4060");
            editor.UpdateGpuMemory(1130, 8192);
            Render("overview", 1200, 820);
            Check("Соцсети · отдельная кнопка справа от меню доступна в заголовке окна",
                !window.Tabs.Children.Contains(window.SocialTab) &&
                System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(window.SocialTab) &&
                window.SocialTab.TranslatePoint(new Point(), window.HeaderRow).X >
                    window.Tabs.TranslatePoint(new Point(window.Tabs.ActualWidth, 0), window.HeaderRow).X &&
                window.SocialTab.ActualWidth >= 36 && window.SocialTab.ActualHeight >= 32 &&
                Find<System.Windows.Shapes.Path>(window.SocialTab).Any() && !Find<TextBlock>(window.SocialTab).Any());
            Check("Обзор распознал профиль «Баланс»", editor.Ready && editor.Selection == 2 && editor.Pending == 0 &&
                editor.Target == files.Legacy && window.GamePicker.Legacy.IsChecked == true &&
                window.RestoreProfile.IsEnabled && window.HomeScroll.ScrollableHeight < 2);

            var firstCard = new GpuSample { Id = "04", Name = "NVIDIA GeForce RTX 3060", Load = 7, Temp = 38,
                MemTotal = 12288, MemUsed = 600, Driver = "621.47", At = DateTime.Now };
            var secondCard = new GpuSample { Id = "2B", Name = "NVIDIA GeForce RTX 5070", Load = 61, Temp = 58,
                MemTotal = 12227, MemUsed = 4100, Driver = "621.47", At = DateTime.Now };
            window.UpdateGpuRows([firstCard, secondCard]);
            for (int n = 0; n < 24; n++)
                foreach (var row in window.gpuRows) row.Trace.Push(row.Card.Load + 5 * Math.Sin(n / 2.0));
            Render("overview-two-gpus", 1200, 820);
            var buttons = Find<Button>(window.GpuRows).ToList();
            Check("Два отдельных графика и две кнопки видеокарт с разной нагрузкой",
                buttons.Count == 2 && Find<UsageTrace>(window.GpuRows).Count() == 2 &&
                Find<TextBlock>(window.GpuRows).Select(t => t.Text).Intersect(["RTX 3060", "RTX 5070", "7%", "61%"]).Count() == 4);
            window.metrics.GpuInventory = [new() { Name = firstCard.Name, Pnp = firstCard.Id, VramGb = 12 },
                new() { Name = secondCard.Name, Pnp = secondCard.Id, VramGb = 12 }];
            window.metrics.Gpu = secondCard;
            buttons[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Render("hardware-two-gpus", 1200, 820);
            Check("По второй кнопке открываются датчики второй карты",
                window.CompModel.Text == secondCard.Name && window.readings[0].Value.Contains("61") &&
                window.FactGpu.Text.Contains("3060") && window.FactGpu.Text.Contains("5070"));
            window.OpenComp(Comp.Gpu, firstCard.Id);
            Check("Карта без показаний не получает нагрузку активной карты",
                window.CompModel.Text == firstCard.Name && window.readings[0].Value == "—");
            window.metrics.GpuInventory = [];
            window.metrics.Gpu = new();
            window.ShowHome();
            window.UpdateGpuRows([new GpuSample { Name = "GeForce RTX 4060", Load = 7 }]);
            editor.UpdateAdapter("GeForce RTX 4060");
            editor.UpdateGpuMemory(1130, 8192);

            var other = XDocument.Load(path);
            other.Root.Element("graphics").Element("MSAA").SetAttributeValue("value", "0");
            other.Save(majestic);
            File.SetLastWriteTimeUtc(majestic, File.GetLastWriteTimeUtc(path));
            byte[] mpInitial = File.ReadAllBytes(majestic);
            Check("При наличии двух XML обнаружен отдельный профиль Majestic RP",
                files.Initial("") == files.Majestic && files.Initial("legacy") == files.Legacy &&
                files.Initial(@"C:\other.xml") == files.Majestic);
            window.GamePicker.Legacy.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("Нажатие на уже выделенную игру запоминает выбор при появлении второго XML", Reopen() == files.Legacy);
            window.GamePicker.Majestic.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("Смена игры перечитывает XML даже при одинаковом времени записи", editor.Target == files.Majestic &&
                Reopen() == files.Majestic && editor.SavedSelection == 4 && !window.RestoreProfile.IsEnabled &&
                editor.GamePicker.Majestic.IsChecked == true && window.GamePath.Text == majestic);
            editor.Choose(0);
            editor.BaselineFps = "75";
            window.QuickReview.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.MainAction.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("Обе кнопки запрашивают подтверждение, не меняя файлы", applyRequests == 2 &&
                requested?.Changes.Count() == editor.Pending && editor.Pending > 0 &&
                File.ReadAllBytes(majestic).SequenceEqual(mpInitial) && !File.Exists(GtaProfile.Backup(majestic)));
            bool applied = requested.Apply(editor.Target.FileName, false, _ => true);
            editor.Refresh(force: true);
            Check("Запись и резервная копия Majestic не меняют Legacy", applied && editor.SavedSelection == 0 &&
                editor.HasBackup && window.RestoreProfile.IsEnabled && File.ReadAllBytes(GtaProfile.Backup(majestic)).SequenceEqual(mpInitial) &&
                File.ReadAllBytes(path).SequenceEqual(initial) && File.ReadAllBytes(GtaProfile.Backup(path)).SequenceEqual(initial));
            Check("После записи нового XML старый исходный FPS сброшен", editor.BaselineFps == "");
            File.Delete(majestic);
            editor.Refresh(force: true);
            Check("Пропавший XML Majestic не переключает редактор на Legacy", !editor.Ready && editor.HasBackup &&
                Reopen() == files.Majestic && editor.UnavailablePath.Text == majestic &&
                editor.RecoveryPicker.Majestic.IsChecked == true);
            Check("Восстановление Majestic использует свою копию", GtaProfile.Restore(editor.Target.FileName, null, _ => true) &&
                File.ReadAllBytes(majestic).SequenceEqual(mpInitial) && File.ReadAllBytes(path).SequenceEqual(initial));
            editor.Refresh(force: true);
            editor.GamePicker.Legacy.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("Выбор Legacy из редактора запоминается и обновляет обзор", editor.Target == files.Legacy &&
                Reopen() == files.Legacy && window.GamePicker.Legacy.IsChecked == true && editor.SavedSelection == 2);

            window.ShowUpdateResult(null, startup: true);
            Check("Текущая версия не отвлекает при запуске", window.UpdateMenu.Visibility == Visibility.Collapsed
                && window.VersionNumber.Text == "v" + AppUpdates.CurrentVersion);
            window.VersionButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Render("updates", 1200, 820);
            Check("Кнопка версии открывает меню с проверкой и результатом", window.UpdateMenu.Visibility == Visibility.Visible
                && window.CheckUpdate.IsEnabled && window.UpdateMessage.Visibility == Visibility.Visible);
            window.CloseUpdateMenu();
            window.UpdateStatus();
            var nextVersion = new Version(Version.Parse(AppUpdates.CurrentVersion).Major + 1, 0, 0).ToString();
            window.ShowUpdateResult(new UpdateInfo(nextVersion, AppUpdates.ReleasesUrl, "", "", 76700000), startup: true);
            window.RefreshUpdateMenu();
            Render("update-available", 1000, 640);
            Check("Новая версия предлагает загрузку без автоматической установки", window.UpdateMenu.Visibility == Visibility.Visible
                && window.UpdateOffer.Visibility == Visibility.Visible && window.DownloadUpdate.IsEnabled
                && window.UpdateHeading.Text.Contains(nextVersion) && window.download == null && window.downloaded == null
                && window.UpdateMenu.ActualHeight < window.PageOverview.ActualHeight);
            window.UpdateLater_Click(null, null);
            Check("После отказа предложение остаётся доступным в меню", window.UpdateMenu.Visibility == Visibility.Collapsed
                && window.VersionHint.Text.Contains(nextVersion));
            window.available = null;
            window.RefreshUpdateMenu();

            var data = new GtaProfile(path);
            editor.UpdateGpuMemory(1130, 3072);
            var comparison = editor.CreateComparison(window);
            Render("profiles-percent", 932, 570, comparison);
            Check("До ввода замера видны проценты и исходный файл", comparison.Rows.Items.Count == 5 &&
                Find<TextBlock>(comparison.Rows).Count(text => text.Text.Contains('%')) == 4 &&
                Find<TextBlock>(comparison.Rows).Any(text => text.Text == "В файле"));
            comparison.BaseFps.Text = "0";
            Check("Неверный замер помечен подсказкой", comparison.FpsHint.Text.Contains("9999"));
            comparison.BaseFps.Text = "90";
            Render("profiles", 932, 570, comparison);
            Check("Базовый FPS и четыре прогноза без обрезки", comparison.SummaryScroll.ScrollableHeight < 1 &&
                Find<TextBlock>(comparison.Rows).Count(text => text.Text.StartsWith("≈ ") && text.Text.EndsWith(" FPS")) == 4 &&
                Find<TextBlock>(comparison.Rows).Any(text => text.Text == "≈ 90 FPS"));
            comparison.DetailsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Render("profile-details", 932, 635, comparison);
            Check("В подробной таблице виден каждый параметр и все четыре пресета",
                comparison.DetailRows.Children.Count == data.Original.Count && comparison.DetailHeader.Children.Count == 6);
            comparison.BaseFps.Text = "72";
            Check("Изменение замера сразу обновляет прогноз в таблице",
                Find<TextBlock>(comparison.DetailHeader).Any(t => t.Text == "Баланс\n≈ 72 FPS"));
            comparison.GamePicker.Majestic.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("Сравнение переключает обе вкладки, сохраняет выбор и сбрасывает замер", Reopen() == files.Majestic &&
                window.GamePicker.Majestic.IsChecked == true && editor.GamePicker.Majestic.IsChecked == true &&
                comparison.BaselineFps == "" && comparison.SourceProfile.Preview(-1).Display("MSAA") == "Выкл.");
            comparison.GamePicker.Legacy.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("После перезапуска с двумя файлами загружается выбранная в сравнении игра",
                Reopen() == files.Legacy && comparison.GamePicker.Legacy.IsChecked == true &&
                comparison.SourceProfile.Preview(-1).Display("MSAA") == "×2" && editor.Pending == 0);
            editor.UpdateGpuMemory(1130, 8192);
            var presets = data.ComparePresets();
            Check("Сравнение без записи в черновик", presets.Length == 4 && presets[2].Count == 0 && !data.Changes.Any());
            foreach (var preset in presets)
            {
                data.Select(preset.Index);
                Check("Оценка и изменения совпадают с выбором " + GtaProfile.Titles[preset.Index],
                    data.EstimateVramMb() == preset.Mb && data.Changes.Count() == preset.Count);
            }
            var quality = (RadioButton)window.QuickProfiles.Choices.Children[3];
            quality.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Render("draft", 1000, 640);
            Check("Выбор профиля показывает черновик", editor.Pending == presets[3].Count &&
                window.DraftBar.Visibility == Visibility.Visible && window.QuickReset.Visibility == Visibility.Visible);
            Check("В минимальном окне доступен черновик", window.MainAction.ActualWidth >= 200 && window.HomeScroll.ScrollableHeight < 3);
            var review = new GraphicsReview(window, data, "Применить профиль «Качество»?", "Перед записью сохраняется резервная копия.", "Применить");
            Render("review", 678, 570, review);

            window.ShowHome(HomeSection.Graphics);
            Render("editor", 1060, 800);
            var fxaa = Find<CheckBox>(editor.Rows).First();
            Check("FXAA включён при первом показе профиля качества", fxaa.IsChecked == true &&
                fxaa.Template.FindName("thumb", fxaa) is FrameworkElement { HorizontalAlignment: HorizontalAlignment.Right });
            window.FilterQuery.Text = "MSAA";
            Render("filter", 1000, 640);
            Check("Поиск по параметрам", editor.EmptyFilter.Visibility == Visibility.Collapsed && window.SubBar.Visibility == Visibility.Visible);
            window.FilterQuery.Text = "missing-setting";
            Check("Пустой результат поиска объяснён", editor.EmptyFilter.Visibility == Visibility.Visible);
            window.FilterQuery.Clear();
            var txaa = GtaProfile.Options.Single(o => o.Key == "TXAA_Enabled");
            var txaaRow = Find<Border>(editor.Rows).Single(x => Equals(x.Tag, txaa));
            var toggle = Find<CheckBox>(txaaRow).Single();
            Check("До включения TXAA бегунок слева", toggle.IsChecked == false &&
                toggle.Template.FindName("thumb", toggle) is FrameworkElement { HorizontalAlignment: HorizontalAlignment.Left });
            toggle.IsChecked = true;
            toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Render("manual", 1080, 900);
            Check("После включения TXAA бегунок справа",
                toggle.Template.FindName("thumb", toggle) is FrameworkElement { HorizontalAlignment: HorizontalAlignment.Right });
            Check("Ручная настройка открывает сравнение", editor.Selection == 4 && Find<GtaComparison>(txaaRow).Any());
            editor.Choose(2);
            Check("Выбор исходного профиля снимает активные правки", editor.Pending == 0);

            window.FilterQuery.Text = "Текстуры";
            var textureRow = Find<Border>(editor.Rows).Single(x => x.Tag is GtaProfile.Option { Key: "TextureQuality" });
            void Adjust(string arrow) => Find<Button>(textureRow).Single(b => Equals(b.Content, arrow))
                .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Adjust("›");
            var preview = Find<GtaComparison>(textureRow).Single();
            preview.BaselineFps = "60";
            Render("textures", 1000, 800);
            string highFps = preview.ProfileFps.Text;
            Check("Очень высокие текстуры снижают прогноз и показывают разницу VRAM",
                preview.OptionFps.Text.Contains('-') && preview.TextureMemory.Text.Contains("+140") && highFps.Contains('-'));
            var manual = editor.CreateComparison(window);
            Render("profile-custom", 932, 630, manual);
            Check("Сравнение показывает тот же замер и прогноз для ручного черновика",
                manual.BaselineFps == "60" && manual.Rows.Items.Count == 6 &&
                Find<TextBlock>(manual.Rows).Any(text => text.Text.StartsWith("≈ ") && text.Text.EndsWith(" FPS") && highFps.Contains(text.Text)));
            manual.DetailsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Render("profile-custom-details", 932, 620, manual);
            Check("Таблица включает ручной черновик", manual.DetailHeader.Children.Count == 7 &&
                manual.DetailRows.Children.OfType<Grid>().All(row => row.Children.Count == 7));
            Check("Шапка и строки таблицы выровнены, у названий профилей нет лишнего переноса",
                Math.Abs(manual.DetailHeader.ActualWidth - manual.DetailRows.ActualWidth) < 1 &&
                manual.DetailHeader.Children.OfType<TextBlock>().All(text => text.ActualHeight is > 0 and < 40));
            Adjust("‹");
            Check("Возврат к исходным текстурам не приписывает прирост от примера", editor.Pending == 0 &&
                preview.ProfileFps.Text.Contains("60 FPS") && preview.OptionFps.Text.Contains("как в файле"));
            Adjust("‹");
            Check("Стандартные текстуры повышают прогноз, исходный XML сохранён", preview.OptionFps.Text.Contains('+') &&
                preview.ProfileFps.Text.Contains('+') && preview.ProfileFps.Text != highFps &&
                preview.TextureMemory.Text.Contains('-') && File.ReadAllBytes(path).SequenceEqual(initial));
            editor.Choose(2);
            window.FilterQuery.Clear();
            Check("Пресет не сбрасывает замер по тому же файлу", editor.BaselineFps == "60");

            IEnumerable<Border> VisibleRows() => editor.Rows.Children.OfType<StackPanel>()
                .Where(group => group.Visibility == Visibility.Visible).SelectMany(group => group.Children.OfType<Border>())
                .Where(row => row.Visibility == Visibility.Visible);
            window.GraphicsStrip.Children[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var screen = Find<ComboBox>(editor.Rows).ToArray();
            var resolution = screen[0];
            var aspect = screen[1];
            Check("Фильтр «Экран» показывает разрешение и соотношение сторон из файла",
                VisibleRows().Count() == 2 && VisibleRows().SelectMany(row => Find<ComboBox>(row)).SequenceEqual(screen) &&
                resolution.SelectedItem is string size && size.StartsWith("1920×1080") && Equals(aspect.SelectedItem, "Авто"));
            window.FilterQuery.Text = "ScreenHeight";
            Check("Поиск по высоте экрана находит выбор разрешения", VisibleRows().Count() == 1 &&
                Find<ComboBox>(VisibleRows().Single()).Single() == resolution);
            window.FilterQuery.Text = "формат";
            Check("Поиск по слову «формат» находит соотношение сторон", VisibleRows().Count() == 1 &&
                Find<ComboBox>(VisibleRows().Single()).Single() == aspect);
            window.GraphicsStrip.Children[1].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            string originalEstimate = editor.EstimatedVram.Text;
            double originalFill = editor.FillBar.ScaleX;
            resolution.SelectedItem = resolution.Items.Cast<string>().Single(item => item.StartsWith("1280×960"));
            string smallerEstimate = editor.EstimatedVram.Text;
            Check("Меньшее разрешение снижает оценку VRAM только в черновике", editor.Pending == 1 &&
                editor.FillBar.ScaleX < originalFill && smallerEstimate != originalEstimate &&
                editor.ProfileSummary.Contains("1280×960") && editor.SavedSummary.Contains("1920×1080"));
            aspect.SelectedItem = "4:3";
            Render("screen", 1000, 640);
            Check("Смена формата при том же числе пикселей сохраняет оценку VRAM",
                editor.Pending == 2 && editor.Selection == 2 && editor.EstimatedVram.Text == smallerEstimate);
            window.MainAction.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var screenReview = new GraphicsReview(window, requested, "Применить настройки экрана?",
                "Закройте игру перед применением. Первая резервная копия останется без изменений.", "Применить");
            Render("screen-review", 678, 334, screenReview);
            Check("Оба изменения экрана показаны до записи, XML и копия не изменились", applyRequests == 3 &&
                screenReview.Rows.Items.Count == 2 && File.ReadAllBytes(path).SequenceEqual(initial) &&
                File.ReadAllBytes(GtaProfile.Backup(path)).SequenceEqual(initial));
            editor.Choose(3);
            Check("Профиль качества сохраняет выбранные параметры экрана", editor.Pending == presets[3].Count + 2 &&
                editor.ProfileSummary.Contains("1280×960") && Equals(Find<ComboBox>(editor.Rows).Last().SelectedItem, "4:3"));
            editor.Choose(2);
            window.ChangedLink.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("В «Изменённых» остались только две настройки экрана", editor.Pending == 2 &&
                VisibleRows().Count() == 2 && VisibleRows().All(row => Find<ComboBox>(row).Any()));
            foreach (var row in VisibleRows().ToArray())
                Find<Button>(row).Single(button => Equals(button.Content, "↶")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("Возврат параметров экрана восстанавливает исходную оценку VRAM и снимает правки",
                editor.Pending == 0 && editor.EstimatedVram.Text == originalEstimate && editor.ProfileSummary.Contains("1920×1080") &&
                Equals(Find<ComboBox>(editor.Rows).Last().SelectedItem, "Авто"));

            graphics.Element("MSAA").SetAttributeValue("value", "0");
            graphics.Document.Save(path);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(3));
            editor.Refresh();
            Check("После ручных правок и возврата к исходному профилю редактор видит новый XML", editor.SavedSelection == 4 && editor.Pending == 0);
            Check("Замер сброшен при внешнем изменении файла", editor.BaselineFps == "");
            data = new GtaProfile(path);
            data.Select(2);
            var local = new GtaComparison();
            foreach (var option in GtaProfile.Options)
            {
                data.Draft[option] = option.Values.Length - 1;
                local.Update(data, option);
                Check("Демонстрация и прогноз · " + option.Label, local.LeftImage.Source != null &&
                    local.RightImage.Source != null && local.ProfileFps.Text.Contains('%'));
                data.Select(2);
            }
            data.Draft[txaa] = 1;
            local.Update(data, txaa);
            Check("Вклад TXAA оценён при MSAA из черновика", local.OptionFps.Text.Contains('-'));
            var shadows = GtaProfile.Options.Single(o => o.Key == "UltraShadows_Enabled");
            data.Select(3);
            local.Update(data, shadows);
            Check("Тени высокого разрешения учитывают качество теней в черновике", local.OptionFps.Text.Contains('-'));
            data.Draft[GtaProfile.Options.Single(o => o.Key == "ShadowQuality")] = 0;
            local.Update(data, shadows);
            Check("Неприменимый эффект отмечен явно", local.OptionFps.Text == "Эффект неактивен");
            File.WriteAllBytes(path, initial);
            editor.Refresh(force: true);
            editor.Choose(3);
            editor.UpdateGpuMemory(1200, 2048);
            Check("Предупреждение о нехватке VRAM", editor.CapacityWarning.Visibility == Visibility.Visible && editor.MemoryWarning.Length > 0);
            window.ShowHome(HomeSection.Lag);
            window.LagPanel.Refresh(window.gtaLag, true, false);
            Render("lag", 1000, 640);
            Check("Выбор вкладки сохраняет черновик и исходный XML", editor.Pending > 0 && File.ReadAllBytes(path).SequenceEqual(initial));

            File.WriteAllText(path, "<Settings>");
            editor.Refresh();
            Check("Внешнее изменение не сбрасывает черновик", editor.Pending > 0);
            editor.Refresh(force: true);
            window.ShowHome(HomeSection.Graphics);
            Render("recovery", 1000, 640);
            editor.EmergencyRestore.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check("Восстановление при повреждённом XML доступно из обоих разделов", restoreRequested &&
                !editor.Ready && window.RestoreProfile.IsEnabled && editor.EmergencyRestore.Visibility == Visibility.Visible);
            File.Delete(path);
            File.Delete(GtaProfile.Backup(path));
            editor.Refresh(force: true);
            window.ShowHome();
            window.GamePath.Text = @"Документы\Rockstar Games\GTA V\settings.xml";
            Render("first-run", 1000, 640);
            Check("Первый запуск без файла и копии", window.SetupTip.Visibility == Visibility.Visible &&
                window.ProfileBlock.Visibility == Visibility.Collapsed && !window.RestoreProfile.IsEnabled);

            window.CheckTools(Check, (name, width, height) => Render(name, width, height));
            CheckScan(Check, Render);
            window.OpenTarget("tab:Соцсети");
            var social = window.PageSocial;
            Motion.Snap(social, OpacityProperty, 1);
            Motion.Snap(social.RenderTransform, TranslateTransform.YProperty, 0);
            Render("social-compact", 1000, 640);
            Check("Соцсети · промокод и обе игры видны в минимальном окне", window.SocialTab.IsChecked == true &&
                window.ToolsTab.IsChecked == false && window.SubBar.Visibility == Visibility.Collapsed &&
                social.Scroll.ViewportHeight > 0 && social.Scroll.ScrollableHeight < 1 && social.Promo.Text == "FANTI" &&
                social.CopyButton.IsEnabled && social.Majestic.ActualWidth > 300 && social.Russia.ActualWidth > 300);
            Render("social", 1200, 820);
            Render("social-small", 850, 580);
            Check("Соцсети · на небольшом экране все кнопки доступны без прокрутки",
                social.Scroll.ScrollableHeight < 1 && Find<Button>(social).All(b => b.ActualHeight > 25));
            string copied = null;
            social.CopyCode(text => copied = text);
            Check("Соцсети · копируется только промокод", copied == "FANTI" && social.CopyLabel.Text == "Скопировано");
            social.CopyCode(_ => throw new System.Runtime.InteropServices.COMException());
            Check("Соцсети · при занятом буфере промокод остаётся видимым", social.Promo.Text == "FANTI" &&
                social.CopyLabel.Text == "Буфер занят" && social.CopyButton.IsEnabled);
            var previous = GameLibrary.DryRun;
            try
            {
                GameLibrary.DryRun = [];
                foreach (var b in new[] { social.YouTube, social.Telegram, social.Suggestions, social.Majestic, social.Russia })
                    b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check("Соцсети · каналы, предложения и регистрация открывают нужные адреса", GameLibrary.DryRun.SequenceEqual([
                    "explorer https://www.youtube.com/@FantiGames", "explorer https://t.me/+yz1HbhfHDD02NGM6",
                    "explorer https://t.me/+yz1HbhfHDD02NGM6", "explorer https://majestic-rp.ru/fanti",
                    "explorer https://russia.online/fanti"]));
            }
            finally { GameLibrary.DryRun = previous; }
        }
        finally
        {
            window.metrics.Dispose();
            window.StopUpdates();
            window.net.Dispose();
            directory.Delete(recursive: true);
        }
        return string.Join(Environment.NewLine, lines);
    }

    // Окна не показываем: настоящий осмотр и чтение журнала запускаются только в Loaded.
    private static void CheckScan(Action<string, bool> check, Action<string, int, int, Window> render)
    {
        var scan = new ScanWindow();
        string[] summaries =
        [
            "AMD Ryzen 5 7600 · 6/12", "GeForce RTX 4060 · 8 ГБ", "32 ГБ DDR5 · 5600 МТ/с",
            "B650 GAMING PLUS WIFI", "2 диска · свободно 43 %", "2560 × 1440 · 144 Гц",
            "Windows 11 Pro", "GTA V Legacy", "В автозагрузке 6",
            "Кабель · 12 мс", "1,8 ГБ", "2 записи о диске"
        ];
        var report = new ScanReport { At = new DateTime(2026, 12, 28, 14, 0, 0), Duration = TimeSpan.FromSeconds(9) };
        for (int i = 0; i < summaries.Length; i++)
        {
            var step = new ScanStepResult { Index = i, Title = SystemScan.StepTitles[i], Summary = summaries[i] };
            if (i == 10) step.Worst = Severity.Info;
            if (i == 11) step.Worst = Severity.Warn;
            report.Steps.Add(step);
            if (i > 5) continue;
            var progress = new ScanProgress { Index = i, Title = step.Title, Count = summaries.Length };
            scan.OnProgress(progress);
            if (i == 5) continue;
            progress.Done = true;
            progress.Summary = step.Summary;
            scan.OnProgress(progress);
        }
        scan.Elapsed.Text = "0:03";
        scan.Progress.BeginAnimation(Meter.ValueProperty, null);
        render("scan", 1000, 680, scan);
        check("Осмотр · все 12 шагов помещаются в исходное окно", scan.ScanPhase.ScrollableHeight < 1 &&
            scan.StepGroups.Children.Count == 4 && Find<GroupHeading>(scan.StepGroups).Count() == 4 &&
            Find<ContentPresenter>(scan.StepGroups).Count(c => c.ContentTemplate != null) == 12);
        check("Осмотр · текущий шаг и подсказка", scan.StepCounter.Text == "Шаг 6 из 12" && scan.NowText.Text.StartsWith("Монитор") &&
            Math.Abs(scan.Progress.Value - 5.0 / 12) < 0.001 &&
            Find<TextBlock>(scan.DevicesSteps).Any(t => t.Text == "Проверяем…") && scan.DoneButton.Visibility == Visibility.Collapsed);
        check("Осмотр · кнопки используют текущую тему", scan.CancelButton.Background == scan.FindResource("Track") &&
            scan.CancelButton.Foreground == scan.FindResource("Ink2"));
        render("scan-compact", 996, 640, scan);
        check("Осмотр · на невысоком экране все группы видны", scan.ScanPhase.ScrollableHeight < 1);
        render("scan-small", 780, 460, scan);
        check("Осмотр · в маленьком окне шаги прокручиваются, отмена доступна",
            scan.ScanPhase.ScrollableHeight > 0 && scan.ScanPhase.ScrollableWidth == 0 && scan.CancelButton.ActualHeight > 25);

        report.Passport.AddRange([
            new() { Label = "Процессор", Value = "AMD Ryzen 5 7600\n6 ядер, 12 потоков · 3,8 ГГц" },
            new() { Label = "Видеокарта", Value = "NVIDIA GeForce RTX 4060\n8 ГБ видеопамяти" },
            new() { Label = "Память", Value = "32 ГБ DDR5\n2 × 16 ГБ · 5600 МТ/с" },
            new() { Label = "Плата", Value = summaries[3] },
            new() { Label = "Диски", Value = "NVMe SSD · 1 ТБ\nC: свободно 430 ГБ\nSATA SSD · 512 ГБ" },
            new() { Label = "Монитор", Value = summaries[5] },
            new() { Label = "Windows", Value = summaries[6] }
        ]);
        report.Findings.Add(new ScanFinding { Severity = Severity.Warn, Kind = LogMarks.Disk, Title = "Ошибки обращения к диску",
            Detail = "За последнюю неделю Windows дважды повторила запрос к накопителю. Это может объяснить короткие зависания." });
        report.Findings.Add(new ScanFinding { Severity = Severity.Info, Title = "Временные файлы занимают 1,8 ГБ",
            Detail = "Во вкладке «Очистка» можно посмотреть найденные файлы и выбрать, что удалить." });
        void Show(string name, int width = 1000, int height = 680)
        {
            scan.ShowResults(report);
            Motion.Snap(scan.ResultPhase, OpacityProperty, 1);
            Motion.Snap(scan.ResultPhase.RenderTransform, TranslateTransform.YProperty, 0);
            render(name, width, height, scan);
        }
        Show("scan-results");
        check("Осмотр · паспорт, замечания и переход к журналу", scan.PassportList.Children.Count == report.Passport.Count &&
            scan.Tally.Children.Count == 2 && Find<Button>(scan.FindingList).Any(b => Equals(b.Content, "Подробнее и что делать")) &&
            scan.DoneButton.ActualWidth > 100 && scan.CancelButton.Visibility == Visibility.Collapsed);
        scan.ReportToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        render("scan-steps", 1000, 680, scan);
        check("Осмотр · к итогам всех шагов можно вернуться без запуска проверки",
            scan.ScanPhase.Visibility == Visibility.Visible && Find<TextBlock>(scan.ServiceSteps).Any(t => t.Text == summaries[^1]));
        scan.ReportToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check("Осмотр · отчёт сохраняется", scan.ResultPhase.Visibility == Visibility.Visible && scan.Report == report);
        report.Findings.Clear();
        Show("scan-clean");
        check("Осмотр · нет замечаний", Find<TextBlock>(scan.FindingList).Any(t => t.Text == "Замечаний нет"));
        report.Steps[4].Error = "Недоступно";
        Show("scan-partial", 780, 460);
        check("Осмотр · частичный результат не скрывает пропущенный шаг",
            scan.StepCounter.Text == "Проверено 11 из 12" && Find<TextBlock>(scan.FindingList).Any(t => t.Text.Contains("«Диски»")));
        scan.ShowResults(null);
        render("scan-failed", 780, 460, scan);
        check("Осмотр · общий сбой не считается успешным", scan.Report == null && scan.ReportToggle.Visibility == Visibility.Collapsed &&
            Find<TextBlock>(scan.FindingList).All(t => t.Text != "Замечаний нет"));

        var log = new LogDetailsWindow(null, LogMarks.Disk, "Ошибки обращения к диску", Severity.Warn, null, null);
        render("scan-loading", 540, 420, log);
        check("Журнал · до загрузки нельзя открыть записи", !log.BtnOpen.IsEnabled && log.Loading.Visibility == Visibility.Visible);
        var details = new LogDetailsReport
        {
            Total = 2, Since = report.At.AddDays(-7), Meaning = "Windows повторила запрос к накопителю. В этот момент игра могла на короткое время зависнуть.",
            Steps = ["Сравните время событий с моментами зависания.", "Проверьте состояние накопителя в разделе «Проверка дисков»."],
            Disks = [new PhysDisk { Name = "NVMe SSD 1 ТБ", Health = "Healthy", BusType = "NVMe", Letters = ["C"] }],
            Events = [new LogEvent { At = report.At, Provider = "disk", Id = 153, Plain = "Повторный запрос к диску", Message = "Операция ввода-вывода повторена." }]
        };
        log.ShowReport(details);
        render("scan-log", 760, 720, log);
        check("Журнал · план действий, состояние диска и записи", log.BtnOpen.IsEnabled && log.Steps.Children.Count == 2 &&
            log.DisksBlock.Visibility == Visibility.Visible && log.Events.Children.Count == 1);
        log.DetailsScroll.ScrollToEnd();
        render("scan-log-small", 540, 420, log);
        check("Журнал · узкое окно без горизонтальной прокрутки", log.DetailsScroll.ScrollableWidth == 0 && log.BtnOpen.ActualHeight >= 32);
        log.ShowReport(new LogDetailsReport { Since = report.At });
        check("Журнал · нет новых записей", !log.BtnOpen.IsEnabled && log.Intro.Text.Contains("Новых записей нет") &&
            log.DisksBlock.Visibility == Visibility.Collapsed && log.Events.Children.Count == 0);
        log.ShowReport(new LogDetailsReport { Failed = true, Since = report.At });
        check("Журнал · при отказе чтения доступен просмотр в Windows", log.BtnOpen.IsEnabled && log.Intro.Text.Contains("Не удалось"));
        log.ShowReport(null);
        check("Журнал · ошибка чтения", !log.BtnOpen.IsEnabled && log.Body.Visibility == Visibility.Collapsed && log.Intro.Text.Contains("Не удалось"));
    }

    // Проверяем содержимое вкладок без опроса сети, запуска диагностики и очистки диска.
    private void CheckTools(Action<string, bool> check, Action<string, int, int> render)
    {
        void Open(int index)
        {
            page = index; // Tab_Checked пропустит запуск служб.
            navigation[page].IsChecked = true;
            for (int i = 0; i < pages.Length; i++)
                pages[i].Visibility = i == page ? Visibility.Visible : Visibility.Collapsed;
            UpdateSheetNo();
        }
        StartupHolder.Children.Remove(StartupBody);
        sections.AddRange(SystemSections.Build(() => StartupBody, () => { }));
        BindSystemCatalog();
        Open(PgSystem);
        render("system-compact", 1000, 640);
        double compactWidth = PageSystem.ActualWidth;
        check("Система · все группы и ссылки на параметры памяти", SystemGroups.Items.Count == 4 && RamLinks.Items.Count == 2);
        render("system", 1200, 820);
        CheckSystemControls(check, render);

        void Preview(string name, ScrollViewer scroll)
        {
            render(name + "-compact", 1000, 640);
            check($"{navigation[page].Content} · минимальное окно", scroll.ViewportWidth > 0 && scroll.ViewportHeight > 200 &&
                scroll.ScrollableWidth == 0 && PageHeading.Visibility == Visibility.Collapsed &&
                ToolStrip.Visibility == Visibility.Visible && pages[page].ActualWidth == compactWidth);
            render(name, 1200, 820);
        }

        const long mb = 1024 * 1024;
        Open(PgTweaks);
        var savedProcesses = ShotProcs;
        try
        {
            ShotProcs = [("chrome", 12, 1760 * mb), ("Discord", 6, 640 * mb), ("steamwebhelper", 7, 520 * mb),
                ("Spotify", 4, 380 * mb), ("Telegram", 1, 265 * mb), ("OneDrive", 2, 182 * mb), ("notepad", 1, 84 * mb)];
            RefreshRamProcesses();
        }
        finally { ShotProcs = savedProcesses; }
        check("Оптимизация · при открытии ничего не выбрано", ramApps.Count == 7 && !BtnFreeRam.IsEnabled && RamSelected.Value == 0);
        ramApps[0].Selected = ramApps[1].Selected = true;
        // На иллюстрации показываем обычный запуск EXE после подтверждения UAC.
        BtnFreeRam.IsEnabled = true;
        RamStatus.Text = "";
        RamNote.Text = "Занято 9,3 ГБ из 16 ГБ";
        RamBar.SetParts([(7, Panels.CInk.B("LineStrong")), (2.3, Panels.CInk.B("Accent")), (6.7, Brushes.Transparent)]);
        Preview("optimization", RamScroll);
        check("Оптимизация · объём выбранных приложений", RamSelected.Value == 2400.0 / 1024 && ClearRam.Visibility == Visibility.Visible);
        ClearRam.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check("Оптимизация · снятие выбора", RamSelected.Value == 0 && !BtnFreeRam.IsEnabled && ramApps.All(a => !a.Selected));
        var link = Find<Button>(RamLinks).Single(b => b.DataContext is SystemSection { Title: "Память в игре" });
        var memory = (SystemSection)link.DataContext;
        memory.View = new Grid(); // Проверяем переход, не запуская опрос памяти.
        link.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check("Оптимизация · ссылка открывает нужное вложение системы", page == PgSystem &&
            SystemDetails.Visibility == Visibility.Visible && SysHost.Content == memory.View && SystemPeers.SelectedItem == memory);
        AllSystem.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        check("Система · возврат в каталог", SystemCatalog.Visibility == Visibility.Visible && SysHost.Content == null);

        Open(PgDiag);
        DiagAttention.ItemsSource = diagAttention;
        DiagInfo.ItemsSource = diagInfo;
        DiagOk.ItemsSource = diagOk;
        ShowBoot(new BootReport { Error = "В журнале пока нет данных о загрузке." });
        WatchLast.Text = "Новых сбоев нет";
        Preview("diagnostics", DiagScroll);
        render("diagnostics-full", 1200, 1080);
        check("Диагностика · до запуска видны описание и обе проверки", DiagPlaceholder.ActualWidth > 0 &&
            DiagTally.Visibility == Visibility.Collapsed && BtnDiag.ActualWidth > 0 && BtnFullScan.ActualWidth > 0);
        AddDiag(new DiagFinding { Level = Severity.Warn, Title = "Мало свободного места", Detail = "На диске C осталось 12 ГБ.",
            Link = "tab:Очистка", LinkText = "Перейти к очистке" });
        AddDiag(new DiagFinding { Level = Severity.Info, Title = "Перезагрузка Windows", Detail = "Для установки обновлений нужна перезагрузка." });
        AddDiag(new DiagFinding { Level = Severity.Ok, Title = "Оперативная память", Detail = "Свободно 6,7 ГБ." });
        DiagPlaceholder.Visibility = Visibility.Collapsed;
        DiagNote.Text = "Проверены журналы Windows за 7 дней, диски, память, видеокарта и настройки.";
        BtnDiag.Content = "Проверить снова";
        DiagTime.Text = "проверено в 14:25";
        ShowDiagTally();
        render("diagnostics-results", 1000, 640);
        check("Диагностика · счётчики соответствуют группам результатов", DiagTally.ActualHeight > 0 &&
            TallyAttention.Value == 1 && TallyInfo.Value == 1 && TallyOk.Value == 1 && DiagHdrAttention.Note == "1");

        Open(PgClean);
        LoadCleanItems();
        CleanList.ItemsSource = cleanShown;
        CleanEmptyList.ItemsSource = cleanEmpty;
        InitUpkeep();
        DisplayDiskSpace("C", 153 * Fmt.Gib, 512 * Fmt.Gib, 0);
        Preview("cleanup", CleanScroll);
        render("cleanup-full", 1200, 1240);
        check("Очистка · до поиска нет выбора и кнопки удаления", cleanShown.Count > 1 &&
            cleanShown.All(c => !c.Selected) && BtnClean.Visibility == Visibility.Collapsed && CleanSelection.Visibility == Visibility.Collapsed);
        scanned = true;
        for (int i = 0; i < cleanAll.Count; i++) cleanAll[i].Bytes = i < 3 ? (3 - i) * 400 * mb : 0;
        ArrangeCleanLists();
        cleanShown[0].Selected = true;
        DisplayDiskSpace("C", 153 * Fmt.Gib, 512 * Fmt.Gib, cleanShown[0].Bytes);
        BtnScan.Style = (Style)FindResource("HomeAction");
        BtnScan.Content = "Найти заново";
        BtnClean.Visibility = Visibility.Visible;
        CleanSummary.Text = "Отметьте, что хотите удалить. Отменить удаление нельзя.";
        render("cleanup-results", 1000, 640);
        check("Очистка · выбранный объём и пустые категории", CleanHero.Text == Fmt.Size(1200 * mb) &&
            CleanSelection.ActualHeight > 0 && cleanEmpty.Count == cleanAll.Count - 3 && DiskAfterBox.Visibility == Visibility.Visible);
        cleanShown[0].Selected = false;
        cleanShown[1].Selected = true;
        check("Очистка · объём меньше гигабайта отображается в МБ", CleanHero.Text == Fmt.Size(800 * mb));

        Open(PgNet);
        net.Router.Host = "192.168.1.1";
        net.AdapterText = "Ethernet · 1 Гбит/с · роутер 192.168.1.1";
        for (int i = 0; i < 60; i++)
        {
            net.Internet.Add(24 + Math.Round(4 * Math.Sin(i) + 2 * Math.Sin(i / 2.0)) + (i % 23 == 0 ? 9 : 0));
            net.Router.Add(.9 + .2 * Math.Cos(i) + (i % 13 == 0 ? .4 : 0));
        }
        DisplayNetwork();
        Preview("network", NetScroll);
        check("Сеть · графики с легендой помещаются при 1200 × 820", NetScroll.ScrollableHeight < 1);
        check("Сеть · графики интернета и роутера", NetInetChart.ActualWidth > 300 && NetRouterChart.ActualWidth > 300 &&
            NetChecksScroll.Visibility == Visibility.Collapsed && NetInetLoss.Value == 0);
        NetChecksChoice.IsChecked = true;
        render("network-checks", 1200, 820);
        check("Сеть · отдельные проверки", NetScroll.Visibility == Visibility.Collapsed &&
            NetChecksScroll.Visibility == Visibility.Visible && NetChecks.BtnDns.ActualWidth > 0);
        NetChecks.ShowDemo();
        render("network-results", 1000, 640);
        OpenTarget("tab:Сеть");
        check("Сеть · при возврате замеры сохранены", NetScroll.Visibility == Visibility.Visible &&
            NetInetPing.Value == net.Internet.Stats().Last && NetChecks.Hops.Items.Count > 0);
    }
}
