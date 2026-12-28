using System.Xml.Linq;

namespace GTAOptimazer.Services;

internal sealed partial class GtaProfile
{
    internal const string ScreenGroup = "Экран";

    // В Legacy формат задаётся кодом, независимо от размеров изображения.
    // https://github.com/oyuh/fivelaunch/blob/9cb6da62af05567e66684162f38e1ead1af815fd/src/lib/gtaSettingsMap.ts#L348-L361
    internal static readonly Option AspectRatio = new(ScreenGroup, "AspectRatio", "Соотношение сторон",
        ["0", "5", "2", "6", "4", "1", "3"], ["Авто", "16:9", "4:3", "16:10", "5:4", "3:2", "5:3"], []);

    private static readonly (int Width, int Height)[] CommonModes =
    [
        (800, 600), (1024, 768), (1152, 864), (1280, 960), (1400, 1050), (1440, 1080), (1600, 1200), (1920, 1440),
        (1280, 1024), (1280, 768), (1440, 960), (1620, 1080),
        (1280, 800), (1440, 900), (1680, 1050), (1920, 1200), (2560, 1600), (3840, 2400),
        (1280, 720), (1360, 768), (1366, 768), (1600, 900), (1920, 1080), (2304, 1296),
        (2560, 1440), (3200, 1800), (3840, 2160), (5120, 2880),
        (2560, 1080), (3440, 1440), (3840, 1600), (5120, 2160), (3840, 1080), (5120, 1440)
    ];

    private (int Width, int Height)[] modes = [];
    private IReadOnlySet<(int Width, int Height)> reportedModes;
    private bool borderless;
    internal Option ResolutionOption { get; private set; }
    internal string[] ResolutionChoices { get; private set; }
    internal string Resolution => ResolutionOption?.Display(Draft[ResolutionOption]);
    internal string SavedResolution => ResolutionOption?.Display(Original[ResolutionOption]);
    internal string SelectedAspect => Draft.TryGetValue(AspectRatio, out int index) && index != 0
        ? AspectRatio.Display(index) : null;
    internal string ResolutionForEstimate => Resolution ?? "1920×1080 (по умолчанию)";
    internal double? FrameScale { get; private set; }
    internal string ScaleNote => FrameScale switch
    {
        null => " · масштаб неизвестен, принят ×1",
        1 => "",
        _ => $" · масштаб ×{FrameScale:0.###}"
    };

    internal string ScreenWarning
    {
        get
        {
            if (borderless) return "В окне без рамки игра может использовать разрешение рабочего стола.";
            if (Resolution == SavedResolution) return null;
            if (reportedModes is { Count: > 0 } && !reportedModes.Contains(modes[Draft[ResolutionOption]]))
                return "Windows не сообщает о поддержке этого разрешения. Игра может сбросить его.";
            return null;
        }
    }

    private static string ModeLabel((int Width, int Height) mode)
    {
        var (w, h) = mode;
        // У некоторых режимов ширина округлена до нескольких пикселей (например, 1366×768).
        string aspect = ((double)w / h) switch
        {
            > 1.77 and < 1.79 => "16:9",
            > 1.59 and < 1.61 => "16:10",
            > 1.32 and < 1.34 => "4:3",
            > 1.24 and < 1.26 => "5:4",
            > 1.49 and < 1.51 => "3:2",
            > 1.66 and < 1.67 => "5:3",
            > 2.32 and < 2.41 => "21:9",
            > 3.55 and < 3.56 => "32:9",
            _ => null
        };
        return aspect == null ? $"{w}×{h}" : $"{w}×{h}  ·  {aspect}";
    }

    private void ReadScreen(XElement root, IReadOnlySet<(int Width, int Height)> displayModes)
    {
        if (root.Elements("video").Count() != 1) return;
        var video = root.Element("video");
        bool Dimension(string name, out int value)
        {
            value = 0;
            return video.Elements(name).Count() == 1 &&
                int.TryParse((string)video.Element(name).Attribute("value"), out value) && value is > 0 and <= 16384;
        }

        if (Dimension("ScreenWidth", out int width) && Dimension("ScreenHeight", out int height))
        {
            // Сохраняем в списке и нестандартное разрешение из файла, даже на другом мониторе.
            modes = CommonModes.Concat(displayModes ?? Enumerable.Empty<(int Width, int Height)>())
                .Append((Width: width, Height: height)).Distinct()
                .OrderByDescending(m => m.Width).ThenByDescending(m => m.Height).ToArray();
            var sizes = modes.Select(m => $"{m.Width}×{m.Height}").ToArray();
            ResolutionChoices = modes.Select(ModeLabel).ToArray();
            ResolutionOption = new(ScreenGroup, "Resolution", "Разрешение", sizes, sizes, []);
            Original[ResolutionOption] = Draft[ResolutionOption] = Array.IndexOf(modes, (width, height));
            reportedModes = displayModes;
            borderless = (string)video.Element("Windowed")?.Attribute("value") == "2";
        }

        // Отсутствующий тег означает «Авто». Создаём его только при явном выборе формата.
        // Незнакомый код, повреждённое или повторяющееся поле оставляем как есть.
        var ratio = video.Element("AspectRatio");
        int index = AspectRatio.Parse(ratio == null ? "0" : (string)ratio.Attribute("value"));
        if (index >= 0 && !video.Elements("AspectRatio").Skip(1).Any())
            Original[AspectRatio] = Draft[AspectRatio] = index;
    }

    private void WriteScreen(XElement video, Option option)
    {
        if (option == ResolutionOption)
        {
            var (width, height) = modes[Draft[option]];
            video.Element("ScreenWidth").SetAttributeValue("value", width);
            video.Element("ScreenHeight").SetAttributeValue("value", height);
            return;
        }

        var aspect = video.Element("AspectRatio");
        if (aspect == null) video.Add(aspect = new XElement("AspectRatio"));
        aspect.SetAttributeValue("value", AspectRatio.Values[Draft[AspectRatio]]);
    }

    private void ReadFrameScale(XElement graphics)
    {
        // SamplingMode масштабирует каждую из двух сторон внутреннего кадра.
        // https://github.com/dxrk666/Majestic-Doctor/blob/a9954a4fba1745c251a885c031493c5e911dc5f9/src/core/settings_checker.cpp#L21-L30
        var sampling = graphics.Element("SamplingMode");
        if (sampling == null) { FrameScale = 1; return; }
        if (graphics.Elements("SamplingMode").Skip(1).Any()) return;
        FrameScale = ((string)sampling.Attribute("value")) switch
        {
            "0" => 1, "1" => .5, "2" => 2d / 3, "3" => .75, "4" => 5d / 6,
            "5" => 1.25, "6" => 1.5, "7" => 1.75, "8" => 2, "9" => 2.5,
            _ => null
        };
    }

    internal double PixelFactor(IReadOnlyDictionary<Option, int> values)
    {
        var (width, height) = ResolutionOption == null ? (1920, 1080)
            : modes[values.GetValueOrDefault(ResolutionOption, Original[ResolutionOption])];
        double scale = FrameScale ?? 1;
        return (double)width * height / (1920 * 1080) * scale * scale;
    }
}
