using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace GTAOptimazer.Services;

internal sealed partial class GtaProfile
{
    private const int MaxBytes = 1024 * 1024;
    internal static string Backup(string path) => path + ".gtaoptimazer.bak";
    internal static bool SupportsTxaa(int msaaIndex) => msaaIndex is 1 or 2; // ×2 или ×4

    private static FileStream OpenSettings(string path, FileShare share = FileShare.Read)
    {
        if (!Path.IsPathFullyQualified(path) || new FileInfo(path).LinkTarget != null)
            throw new IOException("Для настроек GTA V нужен обычный файл без символической ссылки.");
        return new FileStream(path, FileMode.Open, FileAccess.Read, share);
    }

    private static byte[] ReadBytes(FileStream file)
    {
        long length = file.Length;
        if (length > MaxBytes) throw new InvalidDataException("Файл настроек GTA V больше 1 МБ.");
        byte[] bytes = new byte[(int)length];
        file.ReadExactly(bytes);
        return bytes;
    }

    private static byte[] ReadBytes(string path)
    {
        using var file = OpenSettings(path);
        return ReadBytes(file);
    }

    private static XDocument Read(byte[] data)
    {
        using var stream = new MemoryStream(data);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes
        });
        var xml = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        if (xml.Root?.Name != "Settings" || xml.Root.Elements("graphics").Count() != 1)
            throw new InvalidDataException("Неизвестный формат настроек GTA V.");
        return xml;
    }

    internal sealed record Option(string Group, string Key, string Label, string[] Values, string[] Names, int[] Presets)
    {
        public bool Screen => Group == ScreenGroup;
        public bool Slider => Names.Length == 0;
        public bool Toggle => Values[0] == "false";
        public string Display(int index) => Slider ? $"{index} %" : Names[index];
        public int Parse(string raw)
        {
            if (!Slider) return Array.FindIndex(Values, x => string.Equals(x, raw, StringComparison.OrdinalIgnoreCase));
            if (!decimal.TryParse(raw, System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out var n) || n < 0 || n > 1 || n * 100 % 1 != 0) return -1;
            return (int)(n * 100);
        }
    }

    internal static readonly string[] Titles = ["Макс. FPS", "Производительность", "Баланс", "Качество", "Свой вариант"];
    internal static readonly Option[] Options = CreateOptions();

    private static Option[] CreateOptions()
    {
        const string aa = "Сглаживание", quality = "Качество изображения", distance = "Дальность и детализация";
        string[] levels = ["Стандарт", "Высокое", "Очень высокое", "Ультра"];
        string[] samples = ["Выкл.", "×2", "×4", "×8"];
        Option Level(string key, string label, int count, params int[] presets) =>
            new(quality, key, label, new[] {"0","1","2","3"}[..count], levels[..count], presets);
        Option Switch(string group, string key, string label, params int[] presets) =>
            new(group, key, label, ["false","true"], ["Выкл.","Вкл."], presets);
        Option Range(string group, string key, string label, params int[] presets) =>
            new(group, key, label, Enumerable.Range(0,101).Select(i =>
                (i / 100d).ToString("F6", System.Globalization.CultureInfo.InvariantCulture)).ToArray(), [], presets);
        // -1 preserves the value loaded from the game.
        return [
            Switch(aa,"FXAA_Enabled","FXAA",0,1,1,1),
            new(aa,"MSAA","MSAA",["0","2","4","8"],samples,[0,0,1,2]),
            Switch(aa,"TXAA_Enabled","NVIDIA TXAA",0,0,0,0),
            new(aa,"ReflectionMSAA","MSAA отражений",["0","2","4","8"],samples,[0,0,0,0]),
            Level("GrassQuality","Трава",4,0,0,0,1),
            new(quality,"ShadowQuality","Тени",["1","2","3"],levels[..3],[0,0,1,2]),
            Level("TextureQuality","Текстуры",3,0,0,1,2),
            new(quality,"AnisotropicFiltering","Анизотропная фильтрация",["0","2","4","8","16"],[..samples,"×16"],[0,2,3,4]),
            Level("ShaderQuality","Шейдеры",3,0,1,1,2),
            Level("ReflectionQuality","Отражения",4,0,1,1,2),
            Level("WaterQuality","Вода",3,0,1,1,2),
            Level("ParticleQuality","Частицы",3,0,1,1,2),
            new(quality,"Shadow_SoftShadows","Мягкие тени",["0","1","2","3","4","5"],
                ["Резкие","Мягкие","Мягче","Самые мягкие","AMD CHS","NVIDIA PCSS"],[0,1,2,3]),
            new(quality,"SSAO","Затенение SSAO",["0","1","2"],["Выкл.",..levels[..2]],[0,0,1,2]),
            new(quality,"Tessellation","Тесселяция",["0","1","2","3"],["Выкл.",..levels[..3]],[0,0,1,3]),
            Level("PostFX","Постобработка",4,0,1,2,3),
            Switch(quality,"DoF","Глубина резкости",0,0,0,-1),
            Range(quality,"MotionBlurStrength","Размытие в движении",0,0,0,-1),
            Range(distance,"LodScale","Дальность прорисовки",25,50,75,100),
            Range(distance,"MaxLodScale","Расширенная дальность",0,0,0,25),
            Switch(distance,"UltraShadows_Enabled","Тени высокого разрешения",0,0,0,1),
            Switch(distance,"Shadow_LongShadows","Длинные тени",0,0,0,1),
            Switch(distance,"HdStreamingInFlight","Детализация в полёте",0,0,0,1)
        ];
    }

    private readonly byte[] before;
    internal bool SameFileContents(GtaProfile other) => before.AsSpan().SequenceEqual(other.before);
    internal int GraphicsCount { get; }
    internal int MatchingPreset => GraphicsCount == Options.Length
        ? Enumerable.Range(0, 4).FirstOrDefault(i =>
            Original.All(p => p.Key.Screen || p.Key.Presets[i] < 0 || p.Key.Presets[i] == p.Value), 4)
        : 4;
    internal readonly Dictionary<Option,int> Original = new();
    internal readonly Dictionary<Option,int> Draft = new();
    internal IEnumerable<Option> Changes => Draft.Keys.Where(o => Draft[o] != Original[o]);
    internal string Describe(Option o) => $"{o.Label}    {o.Display(Original[o])} → {o.Display(Draft[o])}";

    internal GtaProfile(string path, IReadOnlySet<(int Width, int Height)> displayModes = null)
        : this(ReadBytes(path), displayModes) { }

    private GtaProfile(byte[] data, IReadOnlySet<(int Width, int Height)> displayModes = null)
    {
        before = data;
        var root = Read(before).Root;
        ReadScreen(root, displayModes);

        var graphics = root.Element("graphics");
        ReadFrameScale(graphics);
        foreach (var o in Options)
        {
            if (graphics.Elements(o.Key).Skip(1).Any())
                throw new InvalidDataException($"В settings.xml параметр «{o.Label}» указан несколько раз.");
            int value = o.Parse(graphics.Element(o.Key)?.Attribute("value")?.Value);
            if (value >= 0)
            {
                Original[o] = Draft[o] = value;
                GraphicsCount++;
            }
        }
        if (GraphicsCount == 0) throw new InvalidDataException("В файле нет поддерживаемых параметров графики.");
    }

    internal double EstimateVramMb(bool saved = false, IReadOnlyDictionary<Option, int> values = null)
    {
        var source = values is { Count: > 0 } ? values : saved ? Original : Draft;
        int Level(string key) => source.GetValueOrDefault(Options.First(o => o.Key == key));
        int Cost(string key, params ReadOnlySpan<int> levels) => levels[Level(key)];

        // NVIDIA, Game Setting VRAM Usage (1920×1080). Это модель, не показания драйвера.
        // На диаграмме MSAA и TXAA одного уровня стоят одинаково. Их нельзя складывать.
        // Полные столбцы независимых замеров тоже не складываются. Для оценки совместного
        // расхода принимаем за общую часть 532 МБ (экстраполяция ряда дальности 554, 576,
        // 598 ... к 0%). Одиночные замеры MSAA и текстур при 1080p остаются неизменными.
        const int common = 532;
        int msaa = Cost("MSAA", 0, 666, 847, 1211);
        int textures = Cost("TextureQuality", 0, 1195, 1335);
        int postFx = Cost("PostFX", 0, 9, 52, 52);
        int highResShadows = Level("ShadowQuality") == 2 ? 384 * Level("UltraShadows_Enabled") : 0;
        // Из базовых 1066 МБ при 1080p условно отводим 160 МБ под буферы.
        // Только расход на буферы и постобработку масштабируем по площади кадра.
        int frameBuffers = 160 + Math.Max(0, msaa - common) + postFx +
            (Level("PostFX") < 2 ? 0 : 16 * Level("DoF")) + 8 * Level("FXAA_Enabled");
        double sceneResources = 906 + (msaa > 0 || textures > 0 ? common : 0) + Math.Max(0, textures - common) +
            Cost("ShaderQuality", 0, 7, 7) + Cost("GrassQuality", 0, 16, 32, 64) +
            Cost("ShadowQuality", 0, 83, 179) + highResShadows + 16 * Level("Shadow_LongShadows") +
            Cost("ReflectionQuality", 0, 4, 12, 48) + Cost("ReflectionMSAA", 0, 22, 57, 127) +
            Cost("ParticleQuality", 0, 16, 32) + 0.6 * Level("LodScale") + 2.19 * Level("MaxLodScale") +
            64 * Level("HdStreamingInFlight");
        return sceneResources + frameBuffers * PixelFactor(source);
    }

    internal sealed record Preset(int Index, int Count, IReadOnlyDictionary<Option, int> Values, double Mb, double Workload)
    {
        internal string Display(string key) => Values.FirstOrDefault(p => p.Key.Key == key) is { Key: { } option, Value: var value }
            ? option.Display(value) : "—";
    }

    private Dictionary<Option, int> PresetValues(int preset) => Original.ToDictionary(p => p.Key,
        p => preset < 0 ? p.Value : p.Key.Screen ? Draft[p.Key] :
            p.Key.Presets[preset] < 0 ? p.Value : p.Key.Presets[preset]);

    internal Preset Preview(int index)
    {
        var values = index == 4 ? new Dictionary<Option, int>(Draft) : PresetValues(index);
        return new Preset(index, values.Count(p => p.Value != Original[p.Key]), values,
            EstimateVramMb(values: values), GtaComparisonData.Workload(this, values));
    }

    internal Preset[] ComparePresets() => Enumerable.Range(0, 4).Select(Preview).ToArray();

    internal void Select(int preset)
    {
        foreach (var (o, value) in PresetValues(preset)) Draft[o] = value;
    }

    internal bool Apply(string path, bool undo, Func<string, bool> confirm)
    {
        if (undo) return Restore(path, this, confirm);
        var changes = Changes.ToArray();
        if (changes.Length == 0) return false;
        if (changes.Any(o => o.Key is "MSAA" or "TXAA_Enabled") &&
            Draft.Any(p => p.Key.Key == "TXAA_Enabled" && p.Value == 1) &&
            !Draft.Any(p => p.Key.Key == "MSAA" && SupportsTxaa(p.Value)))
            throw new InvalidDataException("Для TXAA выберите MSAA ×2 или ×4 либо выключите TXAA.");

        var xml = Read(before);
        foreach (var o in changes)
        {
            if (o.Screen) WriteScreen(xml.Root.Element("video"), o);
            else xml.Root.Element("graphics").Element(o.Key).SetAttributeValue("value", o.Values[Draft[o]]);
        }
        // XmlReader нормализует переводы строк, а Save(Stream) добавляет BOM к UTF-8.
        var encoding = xml.Declaration?.Encoding is { Length: > 0 } name ? Encoding.GetEncoding(name) : Encoding.UTF8;
        if (encoding.CodePage == Encoding.UTF8.CodePage) encoding = new UTF8Encoding(false);
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = encoding,
            NewLineChars = before.AsSpan().IndexOf(encoding.GetBytes("\r\n")) >= 0 ? "\r\n" : "\n",
            OmitXmlDeclaration = xml.Declaration == null
        }))
            xml.Save(writer);
        var after = stream.ToArray();
        // Редактор должен открыть записанный XML и прочитать все показанные в сравнении значения.
        // Список разрешений зависит от монитора. Сверяем сами значения, а не индексы в списках.
        static IEnumerable<(string, string)> Settings(Dictionary<Option, int> values) =>
            values.OrderBy(p => p.Key.Key).Select(p => (p.Key.Key, p.Key.Values[p.Value]));
        if (after.Length > MaxBytes || !Settings(Draft).SequenceEqual(Settings(new GtaProfile(after).Original)))
            throw new InvalidDataException("Не удалось проверить новые настройки. Файл игры остался без изменений.");

        var backup = File.Exists(Backup(path)) ? ReadBackup(path) : null;
        string note = backup != null ? "Сохранится первая резервная копия." : "Будет создана резервная копия.";
        if (!confirm(string.Join("\n",changes.Select(Describe)) + "\n\n" + note + " Применить изменения?")) return false;
        Commit(path, before, after, backup);
        return true;
    }

    private static GtaProfile ReadBackup(string path)
    {
        try { return new GtaProfile(Backup(path)); }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            throw new InvalidDataException("Резервная копия не содержит пригодных настроек GTA V. " +
                "Файлы не изменены. Переместите " + Path.GetFileName(Backup(path)) +
                " в другую папку и повторите применение профиля, чтобы создать новую копию.", ex);
        }
    }

    // Восстановление доступно и при отсутствии рабочего профиля. Тогда сохраняем любой
    // оставшийся файл отдельно, даже если его не удалось распознать как XML.
    internal static bool Restore(string path, GtaProfile current, Func<string, bool> confirm)
    {
        var backup = ReadBackup(path);
        // Пока пользователь редактирует черновик, редактор может ещё хранить уже удалённый профиль.
        byte[] expected = File.Exists(path) ? current?.before ?? ReadBytes(path) : null;
        string archive = null;
        if (current == null && expected != null)
            archive = path + $".before-restore-{DateTime.Now:yyyyMMdd-HHmmssfff}.bak";
        string message = $"Восстановить весь settings.xml из копии от {File.GetLastWriteTime(Backup(path)):g}? ";
        if (backup.GraphicsCount < Options.Length)
            message += $"В копии распознано {backup.GraphicsCount} из {Options.Length} параметров графики. ";
        if (archive != null)
            message += $"Текущий файл сохраним рядом под именем {Path.GetFileName(archive)}.";
        else if (expected != null)
            message += "Изменения, сделанные после создания копии, будут потеряны.";
        else message += "Файл настроек отсутствует. Создадим его заново.";
        if (!confirm(message)) return false;
        // Первую проверенную копию сохраняем и после восстановления, в том числе при атрибуте «только чтение».
        Commit(path, expected, backup.before, backup, archive);
        return true;
    }

    private static void Commit(string path, byte[] expected, byte[] after, GtaProfile backup, string archive = null)
    {
        Stage(path, after, tmp =>
        {
            const string changed = "Настройки игры изменились. Загрузите файл заново и проверьте значения.";
            // Сначала проверяем, что копируем именно тот файл, с которым работал редактор.
            if (expected != null && !ReadBytes(path).AsSpan().SequenceEqual(expected))
                throw new IOException(changed);
            string copy = Backup(path);
            if (backup == null)
                Stage(copy, expected, staged => File.Move(staged, copy)); // Без перезаписи появившейся копии.
            using var saved = OpenSettings(copy);
            if (!ReadBytes(saved).AsSpan().SequenceEqual(backup?.before ?? expected))
                throw new IOException("Резервная копия изменилась. Повторите попытку.");
            if (archive != null) Stage(archive, expected, staged => File.Move(staged, archive));
            if (expected == null) File.Move(tmp, path); // Если игра успела создать файл, оставим его на месте.
            else
            {
                // Синхронизация «Документов» могла заменить XML во время записи копий.
                using var original = OpenSettings(path, FileShare.Read | FileShare.Delete);
                if (!ReadBytes(original).AsSpan().SequenceEqual(expected)) throw new IOException(changed);
                File.Replace(tmp, path, null);
            }
        });
        VerifySaved(path, after);
    }

    private static void VerifySaved(string path, byte[] after)
    {
        byte[] actual;
        try { actual = ReadBytes(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new IOException("Файл записан, но прочитать его для проверки не удалось. Загрузите настройки заново. " + ex.Message, ex);
        }
        if (!actual.AsSpan().SequenceEqual(after))
            throw new IOException("После записи файл настроек изменился. Загрузите его заново и проверьте значения.");
    }

    private static void Stage(string path, byte[] data, Action<string> publish)
    {
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                file.Write(data);
                file.Flush(flushToDisk: true);
            }
            publish(tmp);
            created = false;
        }
        finally
        {
            if (created)
                try { File.Delete(tmp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
