using Option = GTAOptimazer.Services.GtaProfile.Option;

namespace GTAOptimazer.Services;

internal static class GtaComparisonData
{
    internal const string Guide = "https://www.nvidia.com/en-us/geforce/news/grand-theft-auto-v-pc-graphics-and-performance-guide/";
    private const string Screens = "https://international.download.nvidia.com/geforce-com/international/comparisons/grand-theft-auto-v/grand-theft-auto-v-";

    // Условная добавка к времени кадра. Масштаб и порядок затрат ориентированы на руководство,
    // конкретные коэффициенты описывают модель приложения, а не результаты замеров NVIDIA.
    internal sealed record Effect(string Focus, double[] Load, string Source = null, string Note = null, string Section = null)
    {
        internal string Link => Source != null ? Screens + Source + ".html"
            : Section != null ? Guide + "#:~:text=" + Uri.EscapeDataString(Section) : Guide;
    }

    private static readonly Dictionary<string, Effect> Effects = new(StringComparer.Ordinal)
    {
        ["FXAA_Enabled"] = new("Смотрите на диагональные рейки и края крыши.", [0, .015], "anti-aliasing-interactive-comparison-1-fxaa-vs-no-aa"),
        ["MSAA"] = new("Смотрите на ступеньки по краям крыши и перил.", [0, .13, .28, .56], "anti-aliasing-interactive-comparison-1-8x-msaa-vs-no-aa"),
        ["TXAA_Enabled"] = new("Смотрите на тонкие рейки. Мерцание лучше заметно в движении.", [0, .04], Note: "Для TXAA нужны совместимая NVIDIA и MSAA ×2 или ×4.", Section: "NVIDIA TXAA Anti-Aliasing"),
        ["ReflectionMSAA"] = new("Смотрите на ступеньки по краям отражённых опор.", [0, .025, .055, .10], Section: "Reflection MSAA"),
        ["GrassQuality"] = new("Смотрите на густоту травы возле тропы и на склоне.", [0, .09, .19, .38], "grass-quality-interactive-comparison-2-ultra-vs-normal", "Разница в FPS сильнее за городом."),
        ["ShadowQuality"] = new("Смотрите на тени ограды и мелкие тени у стены.", [0, .055, .115], Section: "Shadow Quality"),
        ["TextureQuality"] = new("Смотрите на сколы, швы и зерно кирпича.", [0, .01, .02], "texture-quality-interactive-comparison-2-very-high-vs-normal", "Текстуры сильнее влияют на расход VRAM, чем на средний FPS. При нехватке памяти возможны фризы."),
        ["AnisotropicFiltering"] = new("Смотрите на чёткость разметки вдали.", [0, .003, .005, .008, .012], Section: "Anisotropic Filtering"),
        ["WaterQuality"] = new("Сравните рябь на поверхности воды у причала.", [0, .015, .025], Section: "Water Quality"),
        ["Shadow_SoftShadows"] = new("Смотрите на края теней от ограды.", [0, .012, .02, .03, .065, .085], Note: "Доступность AMD CHS и NVIDIA PCSS зависит от видеокарты.", Section: "Soft Shadows"),
        ["SSAO"] = new("Сравните тени в местах соприкосновения стены, двери и пола.", [0, .018, .04], Section: "Ambient Occlusion"),
        ["Tessellation"] = new("Сравните рельеф стволов на переднем плане.", [0, .01, .018, .028], Section: "Tessellation"),
        ["PostFX"] = new("Сравните свечение фонарей на причале.", [0, .025, .06, .09], Note: "Два верхних уровня позволяют включить глубину резкости и размытие в движении.", Section: "Post FX"),
        ["ShaderQuality"] = new("Смотрите на рельеф плитки и блики на мокрой поверхности.", [0, .065, .09], Section: "Shader Quality"),
        ["ReflectionQuality"] = new("Смотрите, сколько деталей причала различимо в воде.", [0, .04, .085, .14], Section: "Reflection Quality"),
        ["ParticleQuality"] = new("Смотрите на форму пара и количество искр.", [0, .035, .075], "particles-quality-interactive-comparison-1-very-high-vs-normal", "Эффект на FPS сильнее, когда много частиц."),
        ["DoF"] = new("Смотрите на резкость дальних зданий за опорой.", [0, .025], Note: "В GTA V эффект требует Post FX на очень высоком или ультра.", Section: "In-Game Depth of Field Effects"),
        ["MotionBlurStrength"] = new("Смотрите на след движущегося фургона.", [0, .025], Note: "В GTA V эффект требует Post FX на очень высоком или ультра.", Section: "Post FX"),
        ["LodScale"] = new("Смотрите на детализацию зданий на среднем плане.", [0, .14], Section: "Distance Scaling"),
        ["MaxLodScale"] = new("Смотрите на крыши и окна зданий у горизонта.", [0, .25], "extended-distance-scaling-interactive-comparison-2-100-percent-vs-0-percent"),
        ["UltraShadows_Enabled"] = new("Смотрите на контур тени от ограды.", [0, .09], Note: "Эффект требует очень высокого качества теней и лучше виден с резкими тенями.", Section: "High Resolution Shadows"),
        ["Shadow_LongShadows"] = new("Смотрите на тень ограды при низком солнце.", [0, .045], Note: "Эффект проявляется на рассвете и закате.", Section: "Long Shadows"),
        ["HdStreamingInFlight"] = new("Смотрите на детали крыш и улиц с высоты.", [0, .06], Note: "Изменение относится к полёту.", Section: "High Detail Streaming While Flying")
    };

    internal static Effect For(Option option) => Effects[option.Key];

    internal static int? ParseFps(string text) => int.TryParse(text, System.Globalization.NumberStyles.None,
        System.Globalization.CultureInfo.InvariantCulture, out int fps) && fps is >= 1 and <= 9999 ? fps : null;

    // Базовый замер относится к файлу. При сравнении одной настройки обе стороны
    // включают остальные правки черновика. Округление выполняется только для вывода.
    internal readonly record struct Forecast(double Saved, double Before, double After, int? Baseline)
    {
        internal double Ratio => Before / After;
        internal double? Fps => Baseline * Saved / After;
        internal string Percent => Signed((Ratio - 1) * 100) + " %";
        internal string Delta => Baseline.HasValue
            ? $"{Signed(Fps.Value - Baseline.Value * Saved / Before)} FPS ({Percent})" : Percent;
        internal string Result => Fps.HasValue ? $"≈ {Fps:0.#} FPS" : Percent;
        private static string Signed(double value) => Math.Abs(value) is > 0 and < .05
            ? (value > 0 ? "↑ <0,1" : "↓ <0,1") : value.ToString("+0.#;-0.#;0");
    }

    internal static double Workload(GtaProfile profile, IReadOnlyDictionary<Option, int> values, Option changed = null, int level = 0)
    {
        int Value(Option option, int saved) => option == changed ? level : saved;
        int FindLevel(string key) => values.Where(p => p.Key.Key == key).Select(p => Value(p.Key, p.Value)).FirstOrDefault();
        int msaa = FindLevel("MSAA");
        int shadows = FindLevel("ShadowQuality");
        int postFx = FindLevel("PostFX");
        double load = 1;

        foreach (var (option, saved) in values)
        {
            if (option.Screen || (option.Key == "TXAA_Enabled" && !GtaProfile.SupportsTxaa(msaa)) ||
                (option.Key == "UltraShadows_Enabled" && shadows != 2) ||
                ((option.Key is "DoF" or "MotionBlurStrength") && postFx < 2)) continue;

            int value = Value(option, saved);
            var weights = For(option).Load;
            load += option.Slider ? weights[1] * value / 100 : weights[value];
        }
        // Упрощённая оценка для упора в GPU. Часть работы не зависит от числа пикселей.
        return load * (.5 + .5 * profile.PixelFactor(values));
    }
}
