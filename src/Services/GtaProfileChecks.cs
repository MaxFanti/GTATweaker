using System.Text;
using System.Xml.Linq;

namespace GTAOptimazer.Services;

// --feature-test GtaProfile <file>. Все операции выполняются на временном XML.
internal sealed partial class GtaProfile
{
    public static string SelfTest()
    {
        var lines = new List<string>();
        void Check(string title, bool ok) => lines.Add((ok ? "OK    " : "FAIL  ") + title);
        static bool Refused(Action attempt)
        {
            try { attempt(); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException) { return true; }
            return false;
        }

        var directory = Directory.CreateTempSubdirectory("GTATweaker-graphics-");
        string path = Path.Combine(directory.FullName, "settings.xml");
        string backup = Backup(path);
        try
        {
            const string sample = """
                <?xml version="1.0" encoding="UTF-8" ?>
                <Settings>
                    <version value="27" />
                    <configSource>SMC_AUTO</configSource>
                    <graphics>
                        <MSAA value="4" />
                        <LodScale value="1.000000" />
                    </graphics>
                </Settings>
                """;
            foreach (string newline in new[] { "\n", "\r\n" })
            foreach (bool bom in new[] { false, true })
            {
                string format = (newline == "\n" ? "LF" : "CRLF") + (bom ? " с BOM" : " без BOM");
                string file = Path.Combine(directory.FullName, format + ".xml");
                File.WriteAllText(file, sample.ReplaceLineEndings(newline), new UTF8Encoding(bom));
                byte[] original = File.ReadAllBytes(file);
                var test = new GtaProfile(file);
                test.Select(0);
                bool applied = test.Apply(file, false, _ => true);
                string text = Encoding.UTF8.GetString(File.ReadAllBytes(file));
                var root = XDocument.Load(file).Root;
                Check($"UTF-8 ({format}) — запись без BOM с исходными переводами строк", applied &&
                    text.StartsWith("<?xml", StringComparison.Ordinal) && text.Contains(newline) &&
                    text.ReplaceLineEndings(newline) == text && root.Element("configSource")?.Value == "SMC_AUTO" &&
                    (string)root.Element("graphics")?.Element("MSAA")?.Attribute("value") == "0" &&
                    (string)root.Element("graphics")?.Element("LodScale")?.Attribute("value") == "0.250000");
                Check($"UTF-8 ({format}) — восстановление исходных байтов",
                    Restore(file, new GtaProfile(file), _ => true) && File.ReadAllBytes(file).SequenceEqual(original));
            }

            var video = new XElement("video", new XElement("ScreenWidth", new XAttribute("value", 2560)),
                new XElement("ScreenHeight", new XAttribute("value", 1440)));
            var extra = new XElement("Other", new XAttribute("value", 7));
            var graphics = new XElement("graphics", Options.Select(o =>
                new XElement(o.Key, new XAttribute("value", o.Values[^1]))), extra);
            new XDocument(new XElement("Settings", graphics, video)).Save(path);
            byte[] initial = File.ReadAllBytes(path);
            var profile = new GtaProfile(path);
            Check("Чтение всех параметров", profile.GraphicsCount == Options.Length && profile.Resolution == "2560×1440");
            CheckPresets(profile, Check);
            Check("Без изменений запись не запускается", !profile.Apply(path, false, _ => throw new InvalidOperationException()));
            double saved = profile.EstimateVramMb();
            profile.Select(0);
            Check("Отдельная оценка VRAM до и после", saved == profile.EstimateVramMb(saved: true) && profile.EstimateVramMb() < saved);
            Check("Оценка VRAM выбранного профиля", profile.EstimateVramMb(saved: true, values: profile.Draft) ==
                profile.EstimateVramMb() && profile.EstimateVramMb(values: profile.Original) == saved);
            Check("Отмена сохраняет XML и не создаёт копию", !profile.Apply(path, false, _ => false) &&
                !File.Exists(backup) && File.ReadAllBytes(path).SequenceEqual(initial));

            for (int i = 0; i < 4; i++)
            {
                profile = new GtaProfile(path);
                profile.Select(i);
                bool applied = profile.Apply(path, false, _ => true);
                var actual = new GtaProfile(path);
                Check(Titles[i], applied && actual.MatchingPreset == i && Options.All(o => actual.Original[o] == profile.Draft[o]));
                Check(Titles[i] + " — код текстур после записи",
                    actual.Original[Options.Single(o => o.Key == "TextureQuality")] == new[] { 0, 0, 1, 2 }[i]);
                var root = XDocument.Load(path).Root;
                Check("Сохранены разрешение, прочие настройки и первая копия",
                    XNode.DeepEquals(video, root.Element("video")) &&
                    XNode.DeepEquals(extra, root.Element("graphics").Element("Other")) &&
                    File.ReadAllBytes(backup).SequenceEqual(initial));
            }

            profile = new GtaProfile(path);
            var last = File.ReadAllBytes(path);
            Check("Отмена восстановления", !profile.Apply(path, true, _ => false) &&
                last.SequenceEqual(File.ReadAllBytes(path)) && File.Exists(backup));
            File.SetAttributes(backup, FileAttributes.ReadOnly);
            try
            {
                Check("Восстановление из копии только для чтения", profile.Apply(path, true, _ => true) &&
                    initial.SequenceEqual(File.ReadAllBytes(path)) && initial.SequenceEqual(File.ReadAllBytes(backup)));
            }
            finally { File.SetAttributes(backup, FileAttributes.Normal); }
            profile = new GtaProfile(path);
            profile.Select(0);
            File.AppendAllText(path, " ");
            byte[] edited = File.ReadAllBytes(path);
            Check("Проверка после записи замечает подмену и сохраняет чужие правки",
                Refused(() => VerifySaved(path, initial)) && File.ReadAllBytes(path).SequenceEqual(edited));
            Check("Внешние правки не перезаписаны", Refused(() => profile.Apply(path, false, _ => true)) &&
                File.ReadAllBytes(path).SequenceEqual(edited));

            File.WriteAllBytes(path, initial);
            foreach (var (name, invalid) in new (string, string)[] {
                ("Пустая копия", ""),
                ("Нет параметров", "<Settings><graphics/></Settings>"),
                ("Повреждённый XML", "<Settings>"),
                ("Повтор параметра", """<Settings><graphics><MSAA value="0"/><MSAA value="2"/></graphics></Settings>"""),
                ("Внешняя схема", """<!DOCTYPE Settings SYSTEM "settings.dtd"><Settings><graphics><MSAA value="0"/></graphics></Settings>""")
            })
            {
                File.WriteAllText(backup, invalid);
                bool Unexpected(string _) => throw new InvalidOperationException("Нельзя предлагать запись с повреждённой копией.");
                Check(name + " — настройки и копия защищены",
                    Refused(() => profile.Apply(path, false, Unexpected)) &&
                    Refused(() => profile.Apply(path, true, Unexpected)) &&
                    File.ReadAllBytes(path).SequenceEqual(initial) && File.ReadAllText(backup) == invalid);
            }
            File.WriteAllBytes(backup, initial);
            Check("Подмена копии при применении", Refused(() => profile.Apply(path, false, _ =>
            {
                File.WriteAllBytes(backup, edited);
                return true;
            })) && File.ReadAllBytes(path).SequenceEqual(initial));
            Check("Подмена копии при восстановлении", Refused(() => profile.Apply(path, true, _ =>
            {
                File.WriteAllBytes(backup, initial);
                return true;
            })) && File.ReadAllBytes(path).SequenceEqual(initial));

            File.Delete(path);
            Check("Нельзя подтвердить запись исчезнувшего файла", Refused(() => VerifySaved(path, initial)) && !File.Exists(path));
            Check("Отмена восстановления пропавшего файла", !Restore(path, null, _ => false) && !File.Exists(path));
            Check("Игра создала файл во время подтверждения", Refused(() => Restore(path, null, _ =>
            {
                File.WriteAllBytes(path, edited);
                return true;
            })) && File.ReadAllBytes(path).SequenceEqual(edited));
            File.Delete(path);
            Check("Восстановление пропавшего файла", Restore(path, null, _ => true) &&
                File.ReadAllBytes(path).SequenceEqual(initial));
            File.Delete(path);
            Check("Восстановление при открытом черновике и пропавшем файле", Restore(path, profile, _ => true) &&
                File.ReadAllBytes(path).SequenceEqual(initial));
            File.WriteAllText(path, "<Settings>");
            Check("Отмена восстановления повреждённого файла", !Restore(path, null, _ => false) &&
                File.ReadAllText(path) == "<Settings>" && !directory.EnumerateFiles("*.before-restore-*.bak").Any());
            Check("Восстановление с сохранением повреждённого файла", Restore(path, null, _ => true) &&
                File.ReadAllText(directory.EnumerateFiles("*.before-restore-*.bak").Single().FullName) == "<Settings>" &&
                File.ReadAllBytes(path).SequenceEqual(initial) && File.ReadAllBytes(backup).SequenceEqual(initial));

            var msaa = Options.Single(o => o.Key == "MSAA");
            var txaa = Options.Single(o => o.Key == "TXAA_Enabled");
            for (int i = 0; i < msaa.Values.Length; i++)
            {
                profile.Draft[msaa] = i;
                profile.Draft[txaa] = 0;
                double baseline = profile.EstimateVramMb();
                profile.Draft[txaa] = 1;
                bool supported = msaa.Values[i] is "2" or "4";
                Check("TXAA без двойного учёта MSAA " + msaa.Display(i), SupportsTxaa(i) == supported &&
                    profile.EstimateVramMb() == baseline);
            }
            File.WriteAllText(path, """<Settings><graphics><MSAA value="8"/><TXAA_Enabled value="false"/></graphics></Settings>""");
            var incompatible = new GtaProfile(path);
            incompatible.Draft[txaa] = 1;
            Check("Нельзя записать TXAA с MSAA ×8", Refused(() => incompatible.Apply(path, false, _ => true)) &&
                new GtaProfile(path).Original[txaa] == 0);

            using (var large = File.Create(path)) large.SetLength(MaxBytes + 1);
            Check("Отказ до чтения слишком большого файла", Refused(() => new GtaProfile(path)));

            File.WriteAllText(path, """<Settings><graphics><MSAA value="3"/><GrassQuality value="2"/></graphics></Settings>""");
            var partial = new GtaProfile(path);
            Check("Неизвестные значения пропущены", partial.Draft.Count == 1 && partial.Draft.Single().Key.Key == "GrassQuality");
            Check("Неполный файл не выдаётся за готовый профиль, текстуры не додумываются",
                partial.MatchingPreset == 4 && partial.ComparePresets().All(p => p.Display("TextureQuality") == "—"));
            CheckScreen(directory.FullName, Check);
            Check("Временные файлы удалены", !directory.EnumerateFiles("*.tmp").Any());
        }
        finally
        {
            foreach (var file in directory.EnumerateFiles()) file.Delete();
            directory.Delete();
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static void CheckPresets(GtaProfile profile, Action<string, bool> check)
    {
        static Option Field(string key) => Options.Single(o => o.Key == key);
        var textures = Field("TextureQuality");
        check("У каждого параметра есть четыре корректных пресета, названия и коэффициенты", Options.All(o =>
            o.Presets.Length == 4 && o.Presets.All(i => i >= -1 && i < o.Values.Length) &&
            (o.Slider || o.Names.Length == o.Values.Length) &&
            GtaComparisonData.For(o).Load.Length == (o.Slider ? 2 : o.Values.Length)));
        var presets = profile.ComparePresets();
        check("Профили упорядочены по оценкам нагрузки и VRAM",
            presets.Zip(presets.Skip(1)).All(p => p.First.Workload < p.Second.Workload && p.First.Mb < p.Second.Mb));
        check("Макс. FPS сбрасывает тяжёлые эффекты даже при максимальных исходных настройках",
            new[] { "FXAA_Enabled", "MSAA", "TXAA_Enabled", "TextureQuality", "ShadowQuality", "Shadow_SoftShadows",
                "Tessellation", "AnisotropicFiltering", "PostFX", "WaterQuality", "SSAO" }
                .All(key => presets[0].Values[Field(key)] == 0));
        check("Для каждого из трёх исходных уровней текстур результат пресетов одинаковый",
            Enumerable.Range(0, 3).All(level =>
            {
                var test = new GtaProfile(Encoding.UTF8.GetBytes($"<Settings><graphics><TextureQuality value='{level}'/></graphics></Settings>"));
                return test.ComparePresets().Select(p => p.Values[textures]).SequenceEqual(new[] { 0, 0, 1, 2 })
                    && test.Original[textures] == level && !test.Changes.Any();
            }));

        var saved = profile.Preview(-1);
        foreach (var preset in presets)
        {
            double Load(int level) => GtaComparisonData.Workload(profile, preset.Values, textures, level);
            var forecasts = Enumerable.Range(0, 3).Select(i =>
                new GtaComparisonData.Forecast(saved.Workload, Load(0), Load(i), 60)).ToArray();
            check(Titles[preset.Index] + " — рост качества текстур меняет прогноз и проценты",
                forecasts[0].Fps > forecasts[1].Fps && forecasts[1].Fps > forecasts[2].Fps &&
                forecasts.Select(f => f.Result).Distinct().Count() == 3 && forecasts.Select(f => f.Percent).Distinct().Count() == 3);
            check(Titles[preset.Index] + " — одинаковый прогноз в карточке и в списке",
                preset.Workload == Load(preset.Values[textures]) &&
                Math.Abs(forecasts[preset.Values[textures]].Fps.Value - 60 * saved.Workload / preset.Workload) < .00001);
        }
        check("Некорректный FPS не подменяется выдуманным замером", GtaComparisonData.ParseFps("60") == 60 &&
            new[] { "", "0", "60.5", "-1", "nan", "10000", "1a" }.All(s => GtaComparisonData.ParseFps(s) == null));
        var depth = Field("DoF");
        var blur = Field("MotionBlurStrength");
        var draft = new Dictionary<Option, int>(profile.Original);
        foreach (int post in new[] { 0, 1, 2, 3 })
        {
            draft[Field("PostFX")] = post;
            draft[depth] = 1;
            double work = GtaComparisonData.Workload(profile, draft);
            double memory = profile.EstimateVramMb(values: draft);
            draft[depth] = 0;
            check($"Зависимость эффектов от Post FX {post} в черновике", (post >= 2) ==
                (work > GtaComparisonData.Workload(profile, draft)) &&
                (post >= 2) == (memory > profile.EstimateVramMb(values: draft)) &&
                (post >= 2) == (GtaComparisonData.Workload(profile, draft) > GtaComparisonData.Workload(profile, draft, blur, 0)));
        }
        check("Просмотр не меняет исходный файл и черновик", !profile.Changes.Any() &&
            profile.Original[textures] == 2 && profile.Draft[textures] == 2);
    }

    private static void CheckScreen(string directory, Action<string, bool> check)
    {
        string path = Path.Combine(directory, "screen.xml");
        const string video = """
            <video><ScreenWidth value="2560"/><ScreenHeight value="1440"/>
            <Windowed value="0"/><RefreshRate value="164"/><AspectRatio value="0"/></video>
            """;
        static string Xml(string screen, string graphics = "") =>
            $"<Settings><graphics><MSAA value=\"0\"/>{graphics}</graphics>{screen}</Settings>";
        static GtaProfile Load(string screen, string graphics = "") => new(Encoding.UTF8.GetBytes(Xml(screen, graphics)));
        File.WriteAllText(path, Xml(video));
        byte[] initial = File.ReadAllBytes(path);
        var profile = new GtaProfile(path, new HashSet<(int, int)> { (2560, 1440), (1792, 1344) });
        var size = profile.ResolutionOption;
        double saved = profile.EstimateVramMb(saved: true);
        profile.Draft[size] = size.Parse("1280×960");
        double smaller = profile.EstimateVramMb();
        profile.Draft[AspectRatio] = Array.IndexOf(AspectRatio.Names, "4:3");
        check("Разрешение и формат независимы, сохранённый расчёт не изменился",
            profile.EstimateVramMb() == smaller && smaller < saved && profile.EstimateVramMb(saved: true) == saved &&
            profile.Changes.Count() == 2 && profile.ScreenWarning != null);
        check("Отмена правок экрана не создаёт копию", !profile.Apply(path, false, _ => false) &&
            !File.Exists(Backup(path)) && initial.SequenceEqual(File.ReadAllBytes(path)));
        foreach (var preset in profile.ComparePresets())
        {
            profile.Select(preset.Index);
            check("Разрешение и формат учтены в сравнении · " + Titles[preset.Index],
                preset.Mb == profile.EstimateVramMb() && preset.Count == profile.Changes.Count() &&
                profile.Resolution == "1280×960" && profile.SelectedAspect == "4:3");
        }
        profile.Select(0);
        bool applied = profile.Apply(path, false, msg => msg.Contains("1280×960") && msg.Contains("4:3"));
        var written = XDocument.Load(path).Root.Element("video");
        string Value(string key) => (string)written.Element(key)?.Attribute("value");
        check("Сохранение 1280×960 и 4:3 не меняет режим окна, частоту и исходную копию", applied &&
            Value("ScreenWidth") == "1280" && Value("ScreenHeight") == "960" && Value("AspectRatio") == "2" &&
            Value("RefreshRate") == "164" && Value("Windowed") == "0" && initial.SequenceEqual(File.ReadAllBytes(Backup(path))));
        profile = new GtaProfile(path);
        profile.Draft[AspectRatio] = Array.IndexOf(AspectRatio.Names, "16:9");
        check("Смена только формата на 16:9", profile.Changes.Single() == AspectRatio &&
            profile.Apply(path, false, _ => true) && new GtaProfile(path) is { SelectedAspect: "16:9", Resolution: "1280×960" } &&
            (string)XDocument.Load(path).Root.Element("video").Element("AspectRatio").Attribute("value") == "5");
        profile = new GtaProfile(path, new HashSet<(int, int)> { (1792, 1344) });
        profile.Draft[profile.ResolutionOption] = profile.ResolutionOption.Parse("1792×1344");
        check("Нестандартное разрешение драйвера читается и без списка мониторов", profile.ScreenWarning == null &&
            profile.Apply(path, false, _ => true) && new GtaProfile(path) is { Resolution: "1792×1344", SelectedAspect: "16:9" });
        check("Откат всех настроек экрана", Restore(path, new GtaProfile(path), _ => true) &&
            initial.SequenceEqual(File.ReadAllBytes(path)));

        var missing = Load("");
        var borderless = Load(video.Replace("Windowed value=\"0\"", "Windowed value=\"2\""));
        check("Оконный режим без рамки отмечен и после чтения файла", borderless.ScreenWarning != null);
        var invalid = Load(video.Replace("2560", "0"));
        var duplicate = Load(video.Replace("</video>", "<ScreenWidth value='1280'/></video>"));
        check("Без надёжного разрешения расчёт для 1080p, запись размеров недоступна",
            new[] { missing, invalid, duplicate, Load(video + video) }.All(p =>
                p.Resolution == null && p.EstimateVramMb() == 1066 && !p.Changes.Any()));
        string unknown = video.Replace("AspectRatio value=\"0\"", "AspectRatio value=\"99\"");
        File.WriteAllText(path, Xml(unknown));
        profile = new GtaProfile(path);
        profile.Draft[profile.ResolutionOption] = profile.ResolutionOption.Parse("1920×1080");
        check("Неизвестный формат сохранён при смене разрешения", !profile.Draft.ContainsKey(AspectRatio) &&
            profile.Apply(path, false, _ => true) &&
            (string)XDocument.Load(path).Root.Element("video").Element("AspectRatio").Attribute("value") == "99");
        File.WriteAllText(path, Xml(video.Replace("<AspectRatio value=\"0\"/>", "")));
        profile = new GtaProfile(path);
        profile.Draft[AspectRatio] = Array.IndexOf(AspectRatio.Names, "4:3");
        check("Отсутствующий формат создаётся по явному выбору", profile.Apply(path, false, _ => true) &&
            new GtaProfile(path).SelectedAspect == "4:3");

        var fourK = Load(video.Replace("2560", "3840").Replace("1440", "2160"));
        double at4k = fourK.EstimateVramMb();
        var msaa = Options.Single(o => o.Key == "MSAA");
        missing.Draft[msaa] = fourK.Draft[msaa] = 3;
        check("При 4K с числом пикселей растут буферы, текстуры не умножаются на четыре",
            at4k == 1066 + 3 * 160 && missing.EstimateVramMb() == 1066 + 1211 &&
            fourK.EstimateVramMb() - at4k > 1211 &&
            Load("", "<TextureQuality value='2'/>").EstimateVramMb() == 1066 + 1335 &&
            Math.Abs(Load(video, "<TextureQuality value='2'/>").EstimateVramMb() - saved - 1335) < .001);
        check("Масштаб рендеринга применяется к обеим сторонам кадра",
            Load("", "<SamplingMode value='1'/>").EstimateVramMb() == 906 + 160 * .25 &&
            Load("", "<SamplingMode value='9'/>").EstimateVramMb() == 906 + 160 * 6.25 &&
            Load("", "<SamplingMode value='14'/>") is { FrameScale: null });
        check("Неактивные эффекты не завышают VRAM",
            Load("", "<PostFX value='0'/><DoF value='true'/><ShadowQuality value='1'/><UltraShadows_Enabled value='true'/>")
                .EstimateVramMb() == 1066);
    }
}
