using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GTAOptimazer.Services;

/// <summary>Поиск запущенной игры по расположению её файла (библиотеки Steam, Riot, Epic, Astrum, Minecraft).</summary>
public static class GameDetector
{
    // У Steam OBS лежит в той же библиотеке, что и игры. Проверяем точные имена,
    // чтобы не исключить, например, Observation или Obscure.
    private static readonly HashSet<string> ObsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "OBS", "obs32", "obs64", "OBS Studio", "obs-studio", "obs_studio", "obsstudio",
        "Streamlabs OBS", "Streamlabs Desktop", "obs-browser-page", "obs-ffmpeg-mux",
        "obs-amf-test", "obs-nvenc-test", "obs-qsv-test", "obs-vst-check",
    };

    internal static bool IsObs(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        name = name.Trim();
        return ObsNames.Contains(name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name);
    }

    internal static bool IsObsPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        path = path.Replace('/', '\\').TrimEnd('\\');
        return IsObs(Path.GetFileName(path)) || Has(path, @"\obs-studio\") || Has(path, @"\OBS Studio\")
            || Has(path, @"\obs_studio\") || Has(path, @"\steamapps\common\OBS\")
            || Has(path, @"\Streamlabs OBS\") || Has(path, @"\Streamlabs Desktop\");
    }

    private static readonly string[] SkipFolders = { "Blender", "Godot Engine", "Steamworks Shared", "SteamVR", "wallpaper_engine" };
    private static readonly string[] SkipExeParts =
    {
        "crash", "launcher", "execpubg", "_be", "_zk", "easyanticheat", "beservice", "start_protected",
        "webhelper", "cefprocess", "overlay", "updater", "installer", "redist",
    };
    private static readonly Dictionary<string, string> Pretty = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PUBG"] = "PUBG: BATTLEGROUNDS",
        ["Rematch"] = "REMATCH",
        ["Backrooms_Escape_Together"] = "Backrooms: Escape Together",
        ["Car Mechanic Simulator 2027 Demo"] = "Car Mechanic Simulator 2027",
    };

    private static CustomGame[] custom = Array.Empty<CustomGame>();

    /// <summary>Игры, добавленные вручную (из настроек). Вызывается при загрузке настроек и после каждого изменения списка.</summary>
    public static void SetCustom(IEnumerable<CustomGame> games) =>
        Volatile.Write(ref custom, games?.Where(g => !string.IsNullOrWhiteSpace(g?.Exe) && !IsObs(g.Name) && !IsObsPath(g.Exe)).Select(g => new CustomGame { Name = g.Name, Exe = g.Exe }).ToArray()
                                   ?? Array.Empty<CustomGame>());

    /// <summary>
    /// Добавленная вручную игра для файла процесса: тот же .exe или любой .exe из папки игры и её подпапок
    /// (часто запускают лаунчер, а играет другой файл рядом — «…-Win64-Shipping.exe»). Служебные файлы — античит, отчёт о сбое,
    /// программа обновления — не в счёт.
    /// </summary>
    public static CustomGame MatchCustom(string path)
    {
        if (string.IsNullOrEmpty(path) || IsObsPath(path)) return null;
        string exe = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        foreach (var g in Volatile.Read(ref custom))
        {
            if (string.Equals(path, g.Exe, StringComparison.OrdinalIgnoreCase)) return g;
            string dir = Path.GetDirectoryName(g.Exe);
            if (string.IsNullOrEmpty(dir) || !CustomGame.FolderUsable(dir)) continue;
            if (path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) && !SkipExeParts.Any(exe.Contains)) return g;
        }
        return null;
    }

    /// <summary>Самопроверка распознавания игр, добавленных вручную (на выдуманных путях, процессы не трогаются).</summary>
    public static string SelfTest()
    {
        var saved = Volatile.Read(ref custom);
        var fails = new List<string>();
        void Check(string what, bool ok) { if (!ok) fails.Add(what); }
        try
        {
            SetCustom(new[]
            {
                new CustomGame { Name = "Моя игра", Exe = @"D:\Games\MyGame\Launcher.exe" },
                new CustomGame { Name = "Из загрузок", Exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "tiny.exe") },
            });
            Check("тот же файл", MatchCustom(@"D:\Games\MyGame\Launcher.exe")?.Name == "Моя игра");
            Check("другой файл в подпапке игры", MatchCustom(@"D:\Games\MyGame\Binaries\Win64\MyGame-Win64-Shipping.exe")?.Name == "Моя игра");
            Check("античит и отчёт о сбое — не игра", MatchCustom(@"D:\Games\MyGame\EasyAntiCheat\EasyAntiCheat_Setup.exe") == null
                                                      && MatchCustom(@"D:\Games\MyGame\CrashReporter.exe") == null);
            Check("соседняя папка — не игра", MatchCustom(@"D:\Games\MyGameTools\Tool.exe") == null && MatchCustom(@"D:\Games\Other\Other.exe") == null);
            Check("из «Загрузок» узнаётся только сам файл", MatchCustom(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "other.exe")) == null
                                                         && MatchCustom(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "tiny.exe"))?.Name == "Из загрузок");
            Check("корень диска и общие папки лаунчеров не годятся как папка игры",
                !CustomGame.FolderUsable(@"D:\") && !CustomGame.FolderUsable(@"D:\SteamLibrary\steamapps\common") && !CustomGame.FolderUsable(@"C:\Games")
                && !CustomGame.FolderUsable(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) && CustomGame.FolderUsable(@"D:\Games\MyGame"));
            Check("пустой путь", MatchCustom(null) == null && MatchCustom("") == null);
            // Частота поиска: в покое реже, на батарее ещё реже, в игре и при открытом окне — как раньше.
            Check("частота поиска: окно 4,5 с, у часов 6 с, на батарее 12 с, в игре 4,5 с",
                PeriodMs(false, false, false) == 4500 && PeriodMs(true, false, false) == 6000 && PeriodMs(true, true, false) == 12000
                && PeriodMs(true, true, true) == 4500 && PeriodMs(false, true, false) == 4500);
            // Проверка «жива ли игра» — на своём процессе (жив) и на несуществующем номере (нет); процессы не меняются.
            Check("игра жива: свой процесс — да, пустой и неверный номер — нет",
                StillRunning(new DetectedGame { Name = "Проверка", Pid = Environment.ProcessId }) && !StillRunning(null)
                && !StillRunning(new DetectedGame { Name = "Проверка", Pid = 0 }) && !StillRunning(new DetectedGame { Name = "Проверка", Pid = int.MaxValue - 1 }));
            // Путь своего процесса читается через общий буфер так же, как раньше через StringBuilder.
            Check("путь процесса: свой файл", string.Equals(PathOf(Environment.ProcessId), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase));
            // Лаунчер → игра (Windrose): запись переходит на новый процесс, только если играют в его окне и старый не рисует кадров.
            Check("запись переходит на новый процесс игры только по окну и без кадров у прежнего",
                SessionRecorder.FollowNewProcess(200, 100, 200, true) && !SessionRecorder.FollowNewProcess(200, 100, 200, false)
                && !SessionRecorder.FollowNewProcess(200, 100, 300, true) && !SessionRecorder.FollowNewProcess(100, 100, 100, true)
                && !SessionRecorder.FollowNewProcess(0, 100, 0, true));
        }
        catch (Exception ex) { fails.Add("исключение: " + ex.Message); }
        finally { Volatile.Write(ref custom, saved); }
        return fails.Count == 0 ? "OK (11 проверок)" : "FAIL: " + string.Join("; ", fails);
    }

    public static List<CustomGame> CustomList() => Volatile.Read(ref custom).Select(g => new CustomGame { Name = g.Name, Exe = g.Exe }).ToList();

    // ── Частота поиска (чистые функции, проверяются в SelfTest) ──
    /// <summary>Пауза между поисками игры, мс: окно открыто или идёт игра — 4,5 с; окно у часов — 6 с, на батарее — 12 с.</summary>
    public static int PeriodMs(bool windowHidden, bool onBattery, bool inGame) => inGame || !windowHidden ? 4500 : onBattery ? 12000 : 6000;

    /// <summary>Во время игры полный перебор процессов (не появилась ли другая игра) — не чаще, мс; между ними — проверка, жива ли игра.</summary>
    public const int FullPassInGameMs = 30000;

    /// <summary>
    /// Процесс найденной игры ещё работает (дёшево: один OpenProcess с минимальными правами, без перебора процессов).
    /// false — завершился или не открывается: тогда нужен полный поиск.
    /// </summary>
    public static bool StillRunning(DetectedGame game)
    {
        if (game == null || game.Pid <= 0) return false;
        IntPtr h = OpenProcess(0x1000, false, game.Pid);
        if (h == IntPtr.Zero) return false;
        try
        {
            if (!GetExitCodeProcess(h, out uint code) || code != StillActive) return false;
        }
        finally { CloseHandle(h); }
        return true;
    }

    private const uint StillActive = 259;

    /// <summary>
    /// Пути процессов с прошлого прохода: номер и имя процесса → путь к файлу. Путь у живого процесса не меняется, поэтому
    /// каждый раз открывать сотни процессов браузера и среды разработки не нужно — открываются только новые. Записи
    /// завершившихся процессов уходят на следующем проходе.
    /// </summary>
    private static Dictionary<(int Pid, string Name), string> pathCache = new();

    /// <summary>Запущенная игра или null. Если подходят несколько процессов, берётся самый «тяжёлый».</summary>
    public static DetectedGame Find()
    {
        string test = Environment.GetEnvironmentVariable("GTAOPTIMAZER_TEST_GAME");   // для проверки записи без настоящей игры
        DetectedGame best = null; long bestMem = 0;
        var known = Volatile.Read(ref pathCache);
        var seen = new Dictionary<(int, string), string>(known.Count + 8);
        foreach (var p in ProcessSnapshot.Get())
        {
            try
            {
                {
                    string name = p.Name;
                    if (IsObs(name)) continue;
                    if (!string.IsNullOrEmpty(test) && name.Equals(test, StringComparison.OrdinalIgnoreCase))
                        return new DetectedGame { Name = "Тестовая игра", Pid = p.Id };
                    long mem = p.Memory;
                    // Игры занимают сотни мегабайт: дешёвый отсев до обращения к процессу. Для добавленных вручную порог ниже —
                    // небольшие и старые игры бывают легче.
                    // Найденные поиском и по поведению (GameFinder) тоже бывают лёгкими — для них порог такой же.
                    bool anyCustom = Volatile.Read(ref custom).Length > 0 || GameFinder.HasIndex;
                    if (mem < (anyCustom ? 60L : 300L) * 1024 * 1024) continue;
                    var key = (p.Id, name);
                    if (!known.TryGetValue(key, out string path)) path = PathOf(p.Id);
                    if (path != null) seen[key] = path;     // не открылся — попробуем в следующий раз
                    string game = Identify(path, name, mem);
                    if (game != null && mem > bestMem) { best = new DetectedGame { Name = game, Pid = p.Id, Path = path }; bestMem = mem; }
                }
            }
            catch { }
        }
        Volatile.Write(ref pathCache, seen);
        // Античит игры (осторожный режим): папка игры, службы, запустившиеся с ней, список — в фоне, процесс игры не открывается.
        AntiCheat.Observe(best?.Name, best?.Path);
        return best;
    }

    internal static string Identify(string path, string name, long mem)
    {
        if (IsObs(name) || IsObsPath(path)) return null;
        string game = MatchCustom(path)?.Name;
        if (game == null && GtaLag.IsGame(name)) game = "Grand Theft Auto V";
        if (game == null && mem >= 300L * 1024 * 1024) game = GameName(path, name);
        return game ?? GameFinder.Match(path, mem);
    }

    /// <summary>Файл похож на игру (лежит в библиотеке Steam, Epic, Riot и т.д.) — такие не предлагается закрывать.</summary>
    public static bool LooksLikeGame(string path) => Identify(path, Path.GetFileNameWithoutExtension(path ?? ""), long.MaxValue) != null;

    /// <summary>Запущена ли сейчас программа из этой папки (игра перезаписывает свои настройки при выходе).</summary>
    public static bool IsRunningFrom(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return false;
        string root = dir.TrimEnd('\\') + "\\";
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                using (p)
                {
                    string path = PathOf(p.Id);
                    if (path != null && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
        }
        return false;
    }

    private static string GameName(string path, string exe)
    {
        if (string.IsNullOrEmpty(path)) return null;
        string lowerExe = exe.ToLowerInvariant();
        if (SkipExeParts.Any(lowerExe.Contains)) return null;

        string folder = FolderAfter(path, @"\steamapps\common\");
        if (folder != null) return SkipFolders.Contains(folder, StringComparer.OrdinalIgnoreCase) ? null : Name(folder);

        if (Has(path, @"\Riot Games\VALORANT\")) return "VALORANT";
        if (Has(path, @"\Riot Games\League of Legends\")) return "League of Legends";

        folder = FolderAfter(path, @"\AstrumPlay\");
        if (folder != null && !Has(path, @"\AppData\")) return Name(folder);

        if (Has(path, @"\Epic Games\") && !Has(path, @"\Epic Games\Launcher\") && !Has(path, @"\Epic Games\UE_") && !Has(path, @"\Epic Online Services\"))
        {
            folder = FolderAfter(path, @"\Epic Games\");
            if (folder != null) return Name(folder);
        }

        if (lowerExe == "javaw" && Has(path, ".minecraft")) return "Minecraft";
        return null;
    }

    private static bool Has(string path, string part) => path.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

    private static string FolderAfter(string path, string marker)
    {
        int i = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        string rest = path[(i + marker.Length)..];
        int slash = rest.IndexOf('\\');
        return slash > 0 ? rest[..slash] : null;
    }

    private static string Name(string folder) => Pretty.TryGetValue(folder, out var nice) ? nice : folder.Replace('_', ' ');

    [ThreadStatic] private static char[] pathBuffer;

    // Путь к файлу процесса с минимальными правами доступа: работает и для процессов, защищённых античитом.
    private static string PathOf(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var buf = pathBuffer ??= new char[1024];
            int size = buf.Length;
            return QueryFullProcessImageName(h, 0, buf, ref size) ? new string(buf, 0, size) : null;
        }
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr h, int flags, [Out] char[] name, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
}

/// <summary>Игра, добавленная вручную: название и файл .exe.</summary>
public class CustomGame
{
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";

    /// <summary>
    /// По папке игры можно узнавать её файлы, только если это действительно папка игры, а не корень диска,
    /// «Program Files», «Загрузки» или рабочий стол: иначе «игрой» стала бы любая программа оттуда.
    /// </summary>
    public static bool FolderUsable(string dir)
    {
        try
        {
            string full = Path.GetFullPath(dir).TrimEnd('\\');
            if (Path.GetPathRoot(full)?.TrimEnd('\\').Equals(full, StringComparison.OrdinalIgnoreCase) == true) return false;
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] broad =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.System),
                user, Path.Combine(user, "Downloads"), Path.Combine(user, "Desktop"), Path.Combine(user, "Documents"),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            };
            if (broad.Any(b => !string.IsNullOrEmpty(b) && b.TrimEnd('\\').Equals(full, StringComparison.OrdinalIgnoreCase))) return false;
            // Общие папки лаунчеров: «…\steamapps\common», «…\Epic Games» — в них лежат все игры сразу.
            string name = Path.GetFileName(full);
            return !new[] { "common", "steamapps", "Epic Games", "Games", "Игры", "AstrumPlay", "Riot Games" }.Contains(name, StringComparer.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>Название по файлу: «Название продукта» из свойств .exe, иначе имя папки игры, иначе имя файла.</summary>
    public static string GuessName(string exe)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            foreach (string s in new[] { info.ProductName, info.FileDescription })
            {
                string t = s?.Trim();
                if (!string.IsNullOrEmpty(t) && t.Length <= 60 && !t.Contains("Unreal", StringComparison.OrdinalIgnoreCase)
                    && !t.Contains("Unity", StringComparison.OrdinalIgnoreCase) && !t.Contains("Launcher", StringComparison.OrdinalIgnoreCase)) return t;
            }
        }
        catch { }
        string dir = Path.GetFileName(Path.GetDirectoryName(exe) ?? "");
        if (!string.IsNullOrEmpty(dir) && !new[] { "bin", "x64", "Win64", "Binaries", "Game" }.Contains(dir, StringComparer.OrdinalIgnoreCase))
            return dir.Replace('_', ' ');
        return Path.GetFileNameWithoutExtension(exe).Replace('_', ' ');
    }
}

public class DetectedGame
{
    public string Name;
    public int Pid;
    /// <summary>Файл процесса игры (прочитан с минимальными правами; null — не прочитался).</summary>
    public string Path;
}

/// <summary>Итог одной игровой сессии.</summary>
public class GameSession
{
    public double? AvgFps { get; set; }
    public double? Low1Fps { get; set; }
    public double? Low01Fps { get; set; }
    /// <summary>Генерация кадров: во сколько раз кадров на экране больше, чем рисовала игра (null — генерации не было).</summary>
    public double? GenFactor { get; set; }
    /// <summary>FPS самой игры без сгенерированных кадров (только при генерации).</summary>
    public double? AppFps { get; set; }
    public double[] FpsSeries { get; set; } = Array.Empty<double>();
    public string Game { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public double AvgCpu { get; set; }
    public double MaxCpu { get; set; }
    public double AvgGpu { get; set; }
    public double MaxGpu { get; set; }
    public double AvgTemp { get; set; }
    public double MaxTemp { get; set; }
    /// <summary>Доля замеров с высокой температурой в краткой сводке без полного графика.</summary>
    public double? HotSamplePct { get; set; }
    /// <summary>Наибольшая температура процессора за игру — из MSI Afterburner, если он был запущен (иначе null).</summary>
    public double? MaxCpuTemp { get; set; }
    public double MinRamGb { get; set; }
    public double MaxVramGb { get; set; }
    public double VramTotalGb { get; set; }
    public double AvgPowerW { get; set; }
    /// <summary>Вентиляторы видеокарты, % от максимальной скорости (есть у сессий начиная с версии 1.3).</summary>
    public double? AvgFanPct { get; set; }
    public double? MaxFanPct { get; set; }
    public double? AvgPingMs { get; set; }
    public double? JitterMs { get; set; }
    public double? LossPct { get; set; }
    public double[] CpuSeries { get; set; } = Array.Empty<double>();
    public double[] GpuSeries { get; set; } = Array.Empty<double>();
    public double[] TempSeries { get; set; } = Array.Empty<double>();
    public List<string> Notes { get; set; } = new();

    // Разбор сессии (есть у сессий, записанных начиная с 18.11.2026).
    public List<FpsDip> Dips { get; set; }
    /// <summary>«Разум» по каждой просадке — теневой режим: версии, улики, вывод (SessionAnalysis.Judge). На экран пока не идёт.</summary>
    public List<MindVerdict> Mind { get; set; }
    /// <summary>Версия «разума», которым посчитано Mind (0 — не считалось).</summary>
    public int MindRules { get; set; }
    public double? BoundGpuPct { get; set; }
    public double? BoundCpuPct { get; set; }
    public double? BoundOtherPct { get; set; }
    /// <summary>Рывков от 150 мс до полусекунды и остановок дольше полусекунды (без загрузок).</summary>
    public int LongStutters { get; set; }
    public int Freezes { get; set; }
    /// <summary>Сколько минут кадров (меню, загрузки, свёрнутая игра) не вошло в FPS и плавность.</summary>
    public double? IdleMinutes { get; set; }
    /// <summary>Старая запись: худший 1 % пришёлся на меню и загрузки, а не на игру — замечания по нему нет.</summary>
    public bool LowInMenus { get; set; }
    /// <summary>Цифра, у которой FPS стоял почти всю игру (лимит); null — лимита не видно.</summary>
    public double? FpsCap { get; set; }
    /// <summary>Лимит, который держал FPS только часть игры, и сколько процентов времени; null — не видно.</summary>
    public double? FpsCapPart { get; set; }
    public double? FpsCapPct { get; set; }
    public double? GpuPowerLimitPct { get; set; }
    public double? GpuThermalLimitPct { get; set; }
    /// <summary>Самая высокая температура видеокарты, при которой срабатывал предел температуры (с 1.5.1; у старых — null).</summary>
    public double? GpuThermalTempC { get; set; }
    /// <summary>Доля времени с сигналом «температура», который температура не подтверждает, и при скольких градусах он был (с 1.6; null — не было).</summary>
    public double? GpuTempSignalPct { get; set; }
    public double? GpuTempSignalC { get; set; }
    public double? GpuHardLimitPct { get; set; }
    public double? AvgGpuClock { get; set; }
    public double? AvgCpuGhz { get; set; }
    public double? CpuSlowPct { get; set; }
    public double? MaxPagesIn { get; set; }
    /// <summary>Замеров, где подгрузка страниц (от 1000/с) и нехватка свободной памяти совпали по времени — настоящая подкачка (у старых — null).</summary>
    public int? PagingSamples { get; set; }
    /// <summary>Был ли включён файл подкачки во время записи (null — сессия записана до 1.6).</summary>
    public bool? Pagefile { get; set; }
    /// <summary>По какой версии правил собраны выводы (SessionAnalysis.RulesVersion); 0 — сессия записана до 1.6.</summary>
    public int Rules { get; set; }
    // Сервер игры
    public string Server { get; set; }
    public double? ServerPingMs { get; set; }
    public double? ServerJitterMs { get; set; }
    public double? ServerLossPct { get; set; }
    public bool ServerPingBlocked { get; set; }
    public int? NetGaps { get; set; }
    public double? NetMaxGapSec { get; set; }

    /// <summary>
    /// Сколько времени реально записано, секунд (есть у сессий начиная с 19.11.2026). End − Start по местным часам врёт:
    /// сон компьютера посреди игры и перевод часов раздували длительность. У старых сессий — null, для них End − Start.
    /// </summary>
    public double? Seconds { get; set; }
    /// <summary>Начало и конец по UTC (у новых сессий; Start/End остаются местным временем, как раньше).</summary>
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }

    // Отчёт после игры (с версии 1.5; у старых сессий всё это null — отчёт показывает то, что есть).
    /// <summary>Сжатый ряд времени кадров и самые заметные рывки.</summary>
    public FrameTimeline Frames { get; set; }
    /// <summary>Плавность 0–100 (см. SessionAnalysis.SmoothnessScore).</summary>
    public double? Smoothness { get; set; }
    public int? Stutters { get; set; }
    public double? StutterPerMin { get; set; }
    /// <summary>Вид рывков: сборка шейдеров, диск, процессор, память, видеопамять.</summary>
    public List<StutterGroup> StutterKinds { get; set; }
    /// <summary>Что ещё нагружало процессор и диск за всю сессию (без самой игры и программы).</summary>
    public List<Culprit> Background { get; set; }
    /// <summary>Отметки на графиках: игра свёрнута, пауза в кадрах, сброс драйвера видеокарты, скачки пинга, виновники.</summary>
    public List<SessionEvent> Events { get; set; }
    /// <summary>Какой видеоадаптер рисовал игру (по счётчикам Windows «GPU Engine» процесса игры).</summary>
    public string GpuUsed { get; set; }
    public bool? GpuUsedIntegrated { get; set; }
    /// <summary>Отдельная видеокарта, которая была в компьютере, но игру не рисовала (только если рисовала встроенная).</summary>
    public string GpuIdle { get; set; }
    /// <summary>Ноутбук: встроенная и отдельная графика переключаются (влияет только на совет, как переключить).</summary>
    public bool? GpuHybrid { get; set; }
    /// <summary>Условия игры: драйвер видеокарты, схема питания, свободная память в начале.</summary>
    public string Driver { get; set; }
    public string PowerPlan { get; set; }
    public double? StartFreeRamGb { get; set; }
    /// <summary>Заметка пользователя: что он менял перед этой игрой.</summary>
    public string UserNote { get; set; }
    /// <summary>Сколько процессора в среднем занимала сама программа вместе с записью кадров, % от всего процессора.</summary>
    public double? AppCpuPct { get; set; }
    /// <summary>Осторожный режим (античит уровня ядра): кадры, сеть игры и опрос процесса игры не записывались. У старых сессий — null.</summary>
    public bool? Cautious { get; set; }
    /// <summary>Чьё решение: auto — по античиту, manual — включил человек, full — человек разрешил полную запись.</summary>
    public string CautiousBy { get; set; }
    /// <summary>Запись кадров возобновилась посреди игры (человек разрешил полную запись): FPS — только с этого момента.</summary>
    public DateTime? FramesFrom { get; set; }
    /// <summary>Античит игры, если известен (название), и работает ли он на уровне ядра.</summary>
    public string AntiCheat { get; set; }
    public bool? AntiCheatKernel { get; set; }

    /// <summary>Итог без первых минут (с версии 1.6): для «Не учитывать начало» в отчёте.</summary>
    public List<SessionHead> Heads { get; set; }

    /// <summary>Этот объект — вид сессии без начала (SessionTrim): сколько минут не учтено, оценка ли это и какая сессия на самом деле.</summary>
    [JsonIgnore] public int TrimMinutes { get; set; }
    [JsonIgnore] public bool TrimEstimate { get; set; }
    [JsonIgnore] public GameSession TrimOf { get; set; }
    internal GameSession Copy() => (GameSession)MemberwiseClone();

    /// <summary>Сессия не легла на диск: причина (null — сохранена). В файл не пишется.</summary>
    [JsonIgnore] public string SaveError { get; set; }
    /// <summary>Подпись в списке сессий: дата, длительность и плавность, если она есть.</summary>
    [JsonIgnore] public string ListCaption => Smoothness is double sm ? Caption + " · " + L.F("плавность {0:0}", sm) : Caption;
    /// <summary>Заметка в списке сессий (пусто — строки нет).</summary>
    [JsonIgnore] public string NoteLine => string.IsNullOrWhiteSpace(UserNote) ? "" : UserNote.Trim().Replace('\n', ' ').Replace("\r", "");

    [JsonIgnore] public TimeSpan Duration => Seconds is double sec ? TimeSpan.FromSeconds(Math.Max(0, sec)) : End - Start;
    [JsonIgnore] public string Title => Game;
    [JsonIgnore] public string Caption => $"{Start:d MMM, HH:mm} · {Fmt.Duration(Duration)}";
}

/// <summary>Запись сессии: копит показания, пока игра запущена, и подводит итог, когда она закрыта.</summary>
public sealed class SessionRecorder
{
    private FpsCapture fps;
    private GameNetMonitor gameNet;
    private Task stopping, saving = Task.CompletedTask;
    private readonly Func<int, DateTime, (FpsCapture, GameNetMonitor)> startCapture;
    private bool recordFps;
    internal ResourceSummary Resources { get; private set; }
    private CautiousDecision cautious;
    private string gameImage, gamePath;
    private int misses, sampleNo;
    private bool linkProbed;
    private DateTime lastBeat;

    public SessionRecorder() : this(StartCapture) { }
    internal SessionRecorder(Func<int, DateTime, (FpsCapture, GameNetMonitor)> start) => startCapture = start;

    // Готовый снимок заменяется целиком. Старый список может ещё читаться в фоне.
    internal event Action<IReadOnlyList<GameSession>> SummarySaved;

    public string CurrentGame { get; private set; }
    public int GamePid { get; private set; }
    public DateTime StartedAt { get; private set; }
    /// <summary>
    /// Номер записи: растёт с каждой новой сессией и не меняется, когда та же сессия переходит на новый процесс игры (лаунчер → игра).
    /// По нему окно отличает «та же игра, другой процесс» от «игру перезапустили».
    /// </summary>
    public int SessionNo { get; private set; }
    public bool IsRecording => CurrentGame != null;
    /// <summary>Измерять кадры через PresentMon (нужны права администратора).</summary>
    public bool RecordFps
    {
        get => recordFps;
        set
        {
            if (recordFps == value) return;
            recordFps = value;
            if (!IsRecording) return;
            if (!value) StopLiveCapture();
            else
            {
                RecheckCautious(force: true);
                StartLiveCapture();
            }
        }
    }
    /// <summary>FPS за последнюю секунду, если идёт запись кадров.</summary>
    public double LiveFps => fps?.LiveFps ?? double.NaN;

    /// <summary>Текущая игра для диагностики и пульта. Вызывать в потоке интерфейса, как и Update.</summary>
    public LiveGameFeed LiveFeed()
    {
        if (CurrentGame == null) return null;
        return new LiveGameFeed
        {
            Pid = GamePid, Game = CurrentGame, Image = gameImage ?? "", Frames = fps,
            NoFps = cautious?.Cautious == true ? "cautious" : !RecordFps ? "off" : fps?.Running == true ? "" : "failed",
            ServerReply = gameNet?.ServerReply() ?? (double.NaN, 0),
        };
    }

    /// <summary>
    /// В этой игре кадры не записываются: осторожный режим (античит уровня ядра или выбор человека) — см. <see cref="CautiousMode"/>.
    /// Раньше это был жёсткий список VALORANT и League of Legends; теперь они попадают сюда по встроенному списку и папке игры.
    /// </summary>
    public static bool SkipsFps(string game) => CautiousMode.For(game).Cautious;

    public void Update(DetectedGame detected, double gpuLoad)
    {
        string game = detected?.Name;
        if (game != null)
        {
            // Другая игра — или та же, но перезапущенная (новый процесс, а прежний закрыт): прежняя сессия закрывается.
            // Иначе запись кадров и сети и «игровые» настройки остались бы привязаны к процессу, которого уже нет.
            if (CurrentGame != null && (CurrentGame != game || (detected.Pid != GamePid && !IsAlive(GamePid)))) Finish();
            if (CurrentGame == null) Begin(detected);
            else if (detected.Pid != GamePid && detected.Pid > 0)
            {
                // Та же игра в другом процессе, а прежний ещё жив (лаунчер → игра, перезапуск игры самой собой): если играют в окне
                // нового процесса, а прежний давно не рисует кадров, замеры переходят на новый.
                var cap = fps;
                bool stale = cap == null || (DateTime.Now - cap.LiveAt).TotalSeconds >= FollowStaleSec;
                if (FollowNewProcess(detected.Pid, GamePid, SessionCulprits.ForegroundPid(), stale)) SwitchProcess(detected);
            }
            misses = 0;
            RecheckCautious();
            UpdateLiveMetrics(gpuLoad);
        }
        else if (CurrentGame != null)
        {
            // Игра могла на секунду пропасть из списка (перезапуск через лаунчер) - не рвём сессию сразу.
            // Замеры рабочего стола за эти секунды в отчёт не идут: на короткой сессии они заметно меняли бы средние.
            if (++misses >= 8) Finish();
        }
    }

    /// <summary>Сколько секунд прежний процесс не рисовал кадров, чтобы запись перешла на новый процесс той же игры.</summary>
    public const double FollowStaleSec = 10;

    /// <summary>
    /// Переходить ли записи на новый процесс той же игры (прежний ещё жив). Только если окно на переднем плане — у нового процесса
    /// (в него и играют) и прежний не рисует кадров (или кадры не записываются): так служебный процесс игры, который вдруг стал
    /// «тяжелее», запись не уведёт. Чистая функция (самопроверка).
    /// </summary>
    public static bool FollowNewProcess(int newPid, int oldPid, int foregroundPid, bool oldFramesStale) =>
        newPid > 0 && newPid != oldPid && foregroundPid == newPid && oldFramesStale;

    private void SwitchProcess(DetectedGame detected)
    {
        GamePid = detected.Pid;
        if (!string.IsNullOrEmpty(detected.Path))
        {
            SetGamePath(detected.Path);
            gameImage = Path.GetFileNameWithoutExtension(detected.Path);
        }
        var decided = CautiousMode.For(CurrentGame, gamePath);
        if (decided.Cautious) cautious = decided;
        CautiousMode.SetCurrent(cautious, GamePid);
        StopLiveCapture();
        StartLiveCapture();
    }

    public void Stop()
    {
        if (CurrentGame != null) Finish();
        try { Task.WhenAll(stopping ?? Task.CompletedTask, saving).Wait(5000); } catch { }
    }

    /// <summary>
    /// Процесс ещё работает. Открывается только с правом PROCESS_QUERY_LIMITED_INFORMATION (код завершения) — так можно и для игр
    /// в осторожном режиме. Нет доступа (защита античита) — считаем живым: рвать сессию из-за этого нельзя.
    /// </summary>
    private static bool IsAlive(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return Marshal.GetLastWin32Error() != 87;      // 87 — такого процесса нет
        try { return !GetExitCodeProcess(h, out uint code) || code == 259; }   // 259 — STILL_ACTIVE
        finally { CloseHandle(h); }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    private void RecheckCautious(bool force = false)
    {
        if (!force && sampleNo % 4 != 0) return;
        var now = CautiousMode.For(CurrentGame, gamePath);
        if (cautious.Cautious)
        {
            if (!now.Cautious && (now.By == "full" || cautious.By == "manual"))
            {
                cautious = now;
                CautiousMode.SetCurrent(cautious, GamePid);
                if (!force) StartLiveCapture();
            }
        }
        else if (now.Cautious)
        {
            cautious = now;
            CautiousMode.SetCurrent(cautious, GamePid);
            StopLiveCapture();
            Log.Info($"осторожный режим для {CurrentGame}: античит {now.AntiCheat?.Name} найден во время игры — замеры кадров и пинга остановлены");
        }
    }

    private void Begin(DetectedGame game)
    {
        SessionNo++;
        CurrentGame = game.Name;
        GamePid = game.Pid;
        StartedAt = DateTime.Now;
        Resources = new();
        misses = sampleNo = 0;
        linkProbed = false;
        SetGamePath(game.Path);
        cautious = CautiousMode.For(game.Name, game.Path);
        CautiousMode.SetCurrent(cautious, game.Pid);
        gameImage = null;
        if (!string.IsNullOrEmpty(game.Path)) gameImage = Path.GetFileNameWithoutExtension(game.Path);
        else if (cautious.AllowProcessOpen)
        {
            try { using var process = Process.GetProcessById(game.Pid); gameImage = process.ProcessName; } catch { }
        }
        StartLiveCapture();
    }

    private void SetGamePath(string path)
    {
        gamePath = path;
        Metrics.GameDrive = path is { Length: > 2 } && path[1] == ':' ? char.ToUpperInvariant(path[0]) : '\0';
    }

    private void StartLiveCapture()
    {
        if (!RecordFps || !cautious.AllowFrames || !cautious.AllowGameNet || GamePid <= 0 || fps != null || gameNet != null) return;
        (fps, gameNet) = startCapture(GamePid, StartedAt);
    }

    private static (FpsCapture, GameNetMonitor) StartCapture(int pid, DateTime startedAt)
    {
        var capture = new FpsCapture { Origin = startedAt, LiveOnly = true };
        if (!capture.Start(pid)) capture = null;
        var watcher = new GameNetMonitor();
        if (!watcher.Start(pid)) { watcher.Dispose(); watcher = null; }
        return (capture, watcher);
    }

    private void StopLiveCapture()
    {
        var capture = fps;
        var watcher = gameNet;
        fps = null;
        gameNet = null;
        if (capture == null && watcher == null) return;
        var previous = stopping;
        var stopFrames = Task.Run(() =>
        {
            try { capture?.Stop(); } catch (Exception ex) { Log.Error("остановка замера FPS", ex); }
        });
        var stop = watcher == null ? stopFrames : Task.WhenAll(stopFrames, Task.Run(watcher.Dispose));
        stopping = previous is { IsCompleted: false } ? Task.WhenAll(previous, stop) : stop;
    }

    private void UpdateLiveMetrics(double gpuLoad)
    {
        sampleNo++;
        if ((DateTime.UtcNow - lastBeat).TotalSeconds >= 60)
        {
            lastBeat = DateTime.UtcNow;
            if (fps?.Running == true) Health.Ok("Кадры (PresentMon)");
            if (gameNet?.Running == true) Health.Ok("Сеть игры");
        }
        if (!linkProbed && sampleNo >= 20 && gpuLoad >= 60 && SessionCulprits.ForegroundPid() == GamePid)
        {
            linkProbed = true;
            ThreadPool.QueueUserWorkItem(_ => HardwareChecks.RecordLinkUnderLoad());
        }
    }

    internal void TrackResources(GpuSample gpu, double total, double avail)
    {
        if (!IsRecording || misses > 0) return;
        Resources.Track(Environment.TickCount64, GamePid > 0 && SessionCulprits.ForegroundPid() == GamePid, gpu, total, avail);
    }

    private void Finish()
    {
        StopLiveCapture();
        var summary = Resources?.Build(StartedAt, DateTime.Now, GtaLag.IsGame(gameImage));
        Resources = null;
        CurrentGame = null;
        SetGamePath(null);
        cautious = null;
        CautiousMode.SetCurrent(null, 0);
        if (summary == null) return;
        // Смена игры и выход могут идти подряд. Пишем в том же порядке и не блокируем окно.
        saving = saving.ContinueWith(_ =>
        {
            try
            {
                if (SessionStore.Add(summary, out var updated) == null)
                    SummarySaved?.Invoke(updated);
            }
            catch (Exception ex) { Log.Error("запись сводки игры", ex); }
        }, TaskScheduler.Default);
    }

    /// <summary>Пересчитать отчёт из замеров, сохранённых предыдущими версиями.</summary>
    internal static void Analyze(GameSession session, List<SessionSample> recorded, FpsResult result, GameNetStats netStats,
                                 double baseGhz, Dictionary<int, string> memory, GpuProbeResult gpuUsed)
    {
            if (result != null)
            {
                session.AvgFps = result.Avg; session.Low1Fps = result.Low1; session.Low01Fps = result.Low01;
                if (result.GenFactor >= 1.6 && result.AppAvg > 0) { session.GenFactor = result.GenFactor; session.AppFps = result.AppAvg; }
                session.FpsSeries = Downsample(result.Series.ToList(), 240);
            }
            // Много данных приходит, а в ответ почти ничего — это загрузка файлов (обновление, карты), а не сервер игры.
            bool download = netStats != null && netStats.InPps >= 20 && netStats.OutPps < 2 && netStats.OutPps < 0.1 * netStats.InPps;
            if (netStats?.Server != null && !download)
            {
                session.Server = netStats.Server;
                session.ServerPingMs = netStats.AvgPingMs; session.ServerJitterMs = netStats.JitterMs; session.ServerLossPct = netStats.LossPct;
                session.ServerPingBlocked = netStats.PingBlocked;
                // Паузы видны, только если сервер шлёт данные часто (от 10 пакетов в секунду): у пошаговых игр их отсутствие ничего не значит.
                if (netStats.InPps >= 10 || netStats.Gaps > 0) 
                {
                    session.NetGaps = netStats.Gaps; session.NetMaxGapSec = netStats.MaxGapSec;
                    // Паузы в меню, на загрузке карты и у свёрнутой игры — не перебои связи.
                    if (netStats.GapTimes.Count == netStats.Gaps && netStats.GapSecs.Count == netStats.Gaps)
                    {
                        // Пауза дольше 10 с — смена сервера, конец матча, меню: не перебой связи.
                        var inGame = SessionAnalysis.GapsInGame(recorded, netStats.GapTimes).Where(i => netStats.GapSecs[i] <= SessionAnalysis.MaxLagGapSec).ToList();
                        session.NetGaps = inGame.Count;
                        session.NetMaxGapSec = inGame.Count > 0 ? inGame.Max(i => netStats.GapSecs[i]) : 0;
                    }
                }
            }
            try { SessionAnalysis.Apply(session, recorded, baseGhz, memory, netStats?.GapTimes); }
            catch (Exception ex) { Log.Error("разбор сессии " + session.Game, ex); }
            // Теневой режим «разума»: что он думает о каждой просадке рядом со старым разбором — только в журнал.
            if (session.Mind is { Count: > 0 } mind)
                Log.Info($"разум (тень), {session.Game}: просадок {mind.Count}, совпало со старым {mind.Count(m => m.Cause == m.Old)}; "
                         + string.Join(", ", mind.Where(m => m.Cause != m.Old).Take(8).Select(m => $"{m.At:HH:mm:ss} {m.Old}→{m.Cause} ({m.Level})")));
            try { SessionAnalysis.ApplyFrames(session, result, recorded); }
            catch (Exception ex) { Log.Error("время кадров " + session.Game, ex); }
            try { SessionCulprits.Apply(session, recorded, result); }
            catch (Exception ex) { Log.Error("виновники и отметки " + session.Game, ex); }
            if (gpuUsed != null)
            {
                session.GpuUsed = gpuUsed.Used; session.GpuUsedIntegrated = gpuUsed.Integrated;
                session.GpuIdle = gpuUsed.Discrete; session.GpuHybrid = gpuUsed.Laptop;
            }
            session.Notes = BuildNotes(session);
    }

    /// <summary>
    /// Ноутбук (там встроенная графика при отдельной — схема с переключением, а не кабель в плате). Общий признак LaptopCheck.Applies
    /// (мобильная платформа, корпус ноутбука или батарея; батарея ИБП не в счёт).
    /// Флаги «гибридной» графики у видеокарт для этого не годятся: Windows ставит их и настольным видеокартам.
    /// </summary>

    private static bool IsLaptop() => LaptopCheck.Applies;

    internal static List<string> BuildNotes(GameSession s)
    {
        var notes = new List<string>();
        if (s.GpuUsedIntegrated == true && !string.IsNullOrEmpty(s.GpuIdle))
            notes.Add(L.F("Игра шла на встроенной графике ({0}), хотя в компьютере есть {1}. Как переключить — написано вверху отчёта.", s.GpuUsed, s.GpuIdle));
        if (s.Smoothness is double sm && sm < 70 && s.StutterPerMin >= 3 && !(s.Frames?.PlayMinutes < 3) && s.StutterKinds is { Count: > 0 })
        {
            var main = s.StutterKinds.FirstOrDefault(g => g.Kind != "other") ?? s.StutterKinds[0];
            // «Чаще всего — …» только если этот вид и правда самый частый: 10 рывков из-за диска при 190 «без видимой причины» — не «чаще всего».
            int unexplained = s.StutterKinds.Where(g => g.Kind == "other").Sum(g => g.Count);
            if (main.Kind != "other" && main.Count < unexplained) main = s.StutterKinds.First(g => g.Kind == "other");
            notes.Add(main.Kind == "other"
                ? L.F("Плавность {0:0} из 100 (рывков в минуту: {1:0.#}). Подробности — в «Виде рывков».", sm, s.StutterPerMin)
                : L.F("Плавность {0:0} из 100 (рывков в минуту: {1:0.#}), чаще всего — {2}. Подробности — в «Виде рывков».", sm, s.StutterPerMin, SessionAnalysis.StutterTitle(main.Kind)));
        }
        if (s.Freezes >= 3)
            notes.Add(L.F("Кадры останавливались дольше чем на полсекунды — {0} (сюда могли попасть и загрузки). Когда именно — на графике «Время кадра».", SessionAnalysis.Times(s.Freezes)));
        int resets = s.Events?.Count(e => e.Kind == "driver") ?? 0;
        if (resets > 0)
            notes.Add(L.F("Драйвер видеокарты сбрасывался во время игры ({0}): экран на секунду гас, игра могла вылететь. Если это повторяется — смотрите раздел «Сбои драйвера» на вкладке «Система».", SessionAnalysis.Times(resets)));
        if (SessionAnalysis.LooksGenerated(s.StutterPerMin, s.AvgFps))
            notes.Add(L.T("Похоже, игра шла с генерацией кадров, а запись её не распознала: худший 1 % и плавность по такой записи посчитать нельзя, поэтому их нет."));
        if (s.LowInMenus && s.Low1Fps > 0)
            notes.Add(L.T("Худший 1 % этой записи набран в меню или лобби, в самой игре он выше. Отделить их в старой записи уже нельзя, в новых они не учитываются."));
        if (SessionAnalysis.RoughLow(s))
            notes.Add(L.F("В среднем {0:0} FPS, а самые долгие кадры (худший 1 %) — как при {1:0} FPS.", s.AvgFps, s.Low1Fps));
        if (s.MinRamGb > 0 && s.MinRamGb < SessionAnalysis.LowRamGb)
            notes.Add(SessionAnalysis.MemoryOthers(s) is { Length: > 0 } others
                ? L.F("Не хватало памяти: в худший момент свободно было {0:0.0} ГБ. Кроме игры, больше всего занимали: {1} — перед игрой их стоит закрыть.", s.MinRamGb, others)
                : L.F("Не хватало памяти: в худший момент свободно было {0:0.0} ГБ. Других тяжёлых программ видно не было — память заняла сама игра вместе с Windows.", s.MinRamGb));
        if (s.Dips is { Count: > 0 })
        {
            var main = s.Dips.GroupBy(d => d.Cause).OrderByDescending(g => g.Count()).First();
            string count = Fmt.Plural(s.Dips.Count, "резкая просадка", "резкие просадки", "резких просадок");
            notes.Add(main.Key == "unknown" || main.Count() * 2 <= s.Dips.Count
                ? L.F("{0} FPS. Разбор каждой — ниже, в «Просадках».", count)
                : L.F("{0} FPS. Вероятная причина чаще всего — {1} ({2} из {3}). Разбор каждой — ниже, в «Просадках».",
                      count, SessionAnalysis.CauseTitle(main.Key), main.Count(), s.Dips.Count));
        }
        if (s.BoundGpuPct == null)
        {
            // Старый способ: по средней загрузке, если подробных замеров нет.
            if (s.AvgGpu >= 93)
                notes.Add(L.F("Игра упиралась в видеокарту (в среднем {0:0} %). Поднять FPS можно настройками графики или {1}.", s.AvgGpu, GameTuning.IsNvidia ? "DLSS" : "FSR / XeSS"));
        }
        bool coolingTipShown = false;
        bool heatSaid = s.GpuThermalLimitPct >= SessionAnalysis.ThrottleNotePct;
        if (heatSaid)
        {
            // Предел температуры ниже 80 °C — не перегрев: так его задаёт ноутбук (тихий режим) или программа разгона.
            double t = s.GpuThermalTempC ?? s.MaxTemp;
            if (t > 0 && t < SessionAnalysis.TempLimitHotC(IsLaptop()))
                notes.Add(IsLaptop()
                    ? L.F("{0:0} % времени под нагрузкой видеокарта держалась у предела температуры, который задаёт ноутбук (около {1:0} °C), и снижала частоту. Это не перегрев. Если нужен FPS — включите режим «Производительность» или «Турбо» (раздел «Ноутбук» на вкладке «Система»).", s.GpuThermalLimitPct, t)
                    : L.F("{0:0} % времени под нагрузкой видеокарта держалась у своего предела температуры (около {1:0} °C) и снижала частоту. Это не перегрев: проверьте, не занижен ли предел температуры в MSI Afterburner или похожей программе.", s.GpuThermalLimitPct, t));
            else
                notes.Add(IsLaptop()
                    ? L.F("{0:0} % времени под нагрузкой видеокарта сбрасывала частоту из-за нагрева.", s.GpuThermalLimitPct) + " " + CoolingTipOnce(ref coolingTipShown)
                    : L.F("{0:0} % времени под нагрузкой видеокарта сбрасывала частоту из-за нагрева. Почистите радиатор и проверьте обдув.", s.GpuThermalLimitPct));
        }
        else if (s.GpuTempSignalPct >= SessionAnalysis.ThrottleNotePct)
            notes.Add(L.F("{0:0} % времени под нагрузкой драйвер сообщал о снижении частоты видеокарты по температуре, но горячей она в это время не была: около {1:0} °C, самое большее за игру — {2:0} °C. На перегрев это не похоже, причину по датчикам не видно.", s.GpuTempSignalPct, s.GpuTempSignalC, s.MaxTemp));
        if (s.GpuHardLimitPct >= SessionAnalysis.ThrottleNotePct)
            notes.Add(IsLaptop()
                ? L.F("{0:0} % времени видеокарта аварийно снижала частоту по сигналу питания. Играйте от зарядки родным адаптером: от батареи или слабого адаптера ноутбуку не хватает мощности.", s.GpuHardLimitPct)
                : L.F("{0:0} % времени видеокарта аварийно снижала частоту по сигналу от блока питания или платы. Проверьте, плотно ли вставлен разъём питания видеокарты.", s.GpuHardLimitPct));
        if (s.CpuSlowPct >= SessionAnalysis.CpuSlowNotePct)
            notes.Add(IsLaptop()
                ? L.F("{0:0} % времени под нагрузкой процессор работал ниже базовой частоты — скорее всего, из-за перегрева или ограничения питания. Играйте от зарядки и не закрывайте отверстия снизу ноутбука.", s.CpuSlowPct)
                :L.F("{0:0} % времени под нагрузкой процессор работал ниже базовой частоты — скорее всего, из-за перегрева или ограничения питания. Проверьте кулер процессора.", s.CpuSlowPct));
        // Подкачка — только если в те же моменты и свободной памяти было мало: много подгружаемых страниц при достатке памяти — это игра
        // читает свои файлы (SessionAnalysis.PagingHurt). Меньше 1 ГБ — уже сказано выше «не хватало памяти».
        if (s.MinRamGb >= SessionAnalysis.LowRamGb && SessionAnalysis.PagingHurt(s))
            notes.Add(L.T("Свободной памяти было мало, и Windows часто читала данные с диска: отсюда могли быть рывки."));
        if (SessionAnalysis.NetTrouble(s))
            notes.Add(L.F("Данные от сервера игры прерывались {0} (самая долгая пауза — {1:0.0} с). В игре это может выглядеть как «телепорты» и запоздалые действия.", SessionAnalysis.Times(s.NetGaps.Value), s.NetMaxGapSec));
        // Горячо — если так было заметную часть игры (от 10 % графика), а не один короткий пик, и о нагреве ещё не сказано выше.
        if (!heatSaid && s.MaxTemp >= SessionAnalysis.HotMaxTempC(IsLaptop()) && SessionAnalysis.HotLong(s.TempSeries, SessionAnalysis.HotMaxTempC(IsLaptop())))   // у ноутбуков видеокарта рассчитана на 87 °C
            notes.Add(IsLaptop()
                ? L.F("Видеокарта нагревалась до {0:0} °C.", s.MaxTemp) + " " + CoolingTipOnce(ref coolingTipShown)
                :L.F("Видеокарта нагревалась до {0:0} °C. Проверьте обдув корпуса.", s.MaxTemp));
        if (s.VramTotalGb > 0 && s.MaxVramGb >= 0.92 * s.VramTotalGb && VramHurt(s))
            notes.Add(L.F("Видеопамять была заполнена почти полностью ({0:0.0} из {1:0.0} ГБ). Снизьте качество текстур.", s.MaxVramGb, s.VramTotalGb));
        if (SessionAnalysis.LossTrouble(s))
            notes.Add(L.F("Терялось {0:0.0} % пакетов на пути в интернет — в сетевой игре это могут быть «телепорты» и рывки.", s.LossPct));
        if (SessionAnalysis.JitterTrouble(s))
            notes.Add(L.F("Пинг «гулял»: разброс {0:0} мс при среднем {1:0} мс.", s.JitterMs, s.AvgPingMs));
        if (notes.Count == 0)
            notes.Add(L.T("Замечаний нет: в записанных показателях проблем не найдено."));
        return notes;
    }

    /// <summary>
    /// Мешала ли заполненная видеопамять. Многие игры нарочно занимают почти всю видеопамять под запас, и само по себе это не беда —
    /// вывод нужен, только если были рывки из-за видеопамяти. Без замера кадров (старые сессии, нет прав) — только при 98 % и выше.
    /// </summary>
    /// <summary>
    /// Видеопамять мешала — только если рывки разобраны как нехватка видеопамяти. Без записи кадров (нет прав, осторожный режим)
    /// доказательств нет: игры занимают почти всю видеопамять нарочно, а замер — по всей видеокарте, а не по игре.
    /// </summary>
    internal static bool VramHurt(GameSession s) => s.StutterKinds != null && s.Smoothness < 75
        && s.StutterKinds.Where(k => k.Kind == "vram").Sum(k => k.Count) is int n && n >= 5 && n >= 0.3 * s.StutterKinds.Sum(k => k.Count);

    /// <summary>Совет по охлаждению ноутбука — один раз на отчёт.</summary>
    private static string CoolingTipOnce(ref bool shown)
    {
        if (shown) return "";
        shown = true;
        return LaptopCheck.CoolingTip();
    }


    /// <summary>Сжимает ряд до заданного числа точек усреднением (для графика в отчёте).</summary>
    private static double[] Downsample(List<double> values, int target)
    {
        if (values.Count <= target) return values.ToArray();
        var result = new double[target];
        for (int i = 0; i < target; i++)
        {
            int from = (int)((long)i * values.Count / target), to = Math.Max(from + 1, (int)((long)(i + 1) * values.Count / target));
            double sum = 0; int n = 0;
            for (int k = from; k < to && k < values.Count; k++) if (!double.IsNaN(values[k])) { sum += values[k]; n++; }
            result[i] = n > 0 ? sum / n : double.NaN;
        }
        return result;
    }
}

/// <summary>История сессий и настройки в папке %LOCALAPPDATA%\GTAOptimazer.</summary>
public static class SessionStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string Folder
    {
        get
        {
            // GTAOPTIMAZER_DATA — отдельная папка данных для проверок, чтобы подставные данные не смешались с настоящими.
            string dir = Environment.GetEnvironmentVariable("GTAOPTIMAZER_DATA") is { Length: > 0 } test ? test
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GTAOptimazer");
            // С правами администратора по ссылке не пишем: любая программа могла бы подменить папку ссылкой на чужую. Убирается только сама ссылка.
            if (!linkChecked)
            {
                linkChecked = true;
                try { var di = new DirectoryInfo(dir); if (di.Exists && (di.Attributes & FileAttributes.ReparsePoint) != 0 && Shell.IsAdmin()) di.Delete(); } catch { }
            }
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static bool linkChecked;

    private static string SessionsFile => Path.Combine(Folder, "sessions.json");

    /// <summary>
    /// Все сессии. Файл пишется атомарно (временный файл + подмена с копией «.bak»), поэтому при сбое берётся копия.
    /// Если испорчены оба, записи вытаскиваются по одной: одна битая запись не прячет остальные.
    /// Чтение идёт под тем же замком, что и запись: иначе чтение посреди подмены приняло бы занятый файл за испорченный.
    /// </summary>
    public static List<GameSession> Load()
    {
        lock (AtomicFile.LockFor(SessionsFile))
        {
            try
            {
                var list = AtomicFile.Read(SessionsFile, text => JsonSerializer.Deserialize<List<GameSession>>(text, Json));
                if (list != null) { RepairOld(list); return list; }
                foreach (var path in new[] { SessionsFile, SessionsFile + ".bak" })
                {
                    if (!File.Exists(path)) continue;
                    // Исходный файл сохраняется рядом — иначе следующая запись сессии молча затёрла бы всю историю.
                    KeepBroken();
                    var salvaged = Salvage(path);
                    if (salvaged.Count > 0)
                    {
                        Log.Info($"sessions.json испорчен: по одной восстановлено {salvaged.Count} сессий из {Path.GetFileName(path)}");
                        RepairOld(salvaged);
                        return salvaged;
                    }
                }
                if (File.Exists(SessionsFile)) Health.Fail("Запись сессий", L.T("sessions.json не читается — копия сохранена как sessions.unreadable.json"));
            }
            catch (Exception ex) { KeepBroken(); Health.Fail("Запись сессий", L.F("чтение сессий: {0}", ex.Message)); }
            return new List<GameSession>();
        }
    }

    /// <summary>
    /// Сессии, записанные до 1.5.1, могли содержать ложные выводы («не хватало памяти» при достатке свободной, «нагрев» при 70 °C
    /// или по сигналу питания). Исправляем их при чтении (в памяти; файл перезапишется при следующей записи сессии).
    /// </summary>
    internal static void RepairOld(List<GameSession> list)
    {
        // Пустые записи («null» в файле, правка вручную) отчёт и списки не переварили бы — их просто нет.
        list.RemoveAll(s => s == null);
        foreach (var s in list)
        {
            try
            {
                s.Dips?.RemoveAll(d => d == null);
                s.StutterKinds?.RemoveAll(k => k == null);
                s.Events?.RemoveAll(e => e == null);
                s.Notes?.RemoveAll(n => n == null);
                // Пересмотр убрал лишние просадки — и вывод «4 просадки» должен совпасть со списком.
                bool reconsidered = SessionAnalysis.Reconsider(s) && s.Dips != null;
                bool notesWrong = s.Notes != null && (s.Notes.Any(n => n.Contains("файлу подкачки") || n.Contains("page file"))
                                  && !(s.MinRamGb > 0 && s.MinRamGb < SessionAnalysis.TightRamGb(SessionAnalysis.TotalRamGb())));
                bool heatWrong = s.GpuThermalLimitPct >= 5 && (s.GpuThermalTempC ?? s.MaxTemp) is double t && t > 0 && t < SessionAnalysis.TempLimitHotC(LaptopCheck.Applies);
                // Замечания — чистая функция сохранённых полей, поэтому у сессий с подробными замерами (MaxPagesIn есть с 1.2)
                // они пересобираются всегда: так к старым отчётам применяются исправленные правила и язык интерфейса.
                bool repaired = SessionAnalysis.RepairOld(s);
                if (SessionAnalysis.ReconsiderTemp(s)) repaired = true;
                if (SessionAnalysis.ReconsiderLobby(s)) repaired = true;
                if (repaired || notesWrong || heatWrong || reconsidered || s.MaxPagesIn != null)
                    s.Notes = SessionRecorder.BuildNotes(s);
            }
            catch (Exception ex) { Log.Error("исправление старой сессии", ex); }
        }
    }

    private static List<GameSession> Salvage(string path)
    {
        var list = new List<GameSession>();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                try { if (item.Deserialize<GameSession>(Json) is { } s) list.Add(s); } catch { }
            }
        }
        catch (Exception ex) { Log.Error("разбор " + Path.GetFileName(path) + " по записям", ex); }
        return list;
    }

    /// <summary>Копия файла сессий, который не удалось прочитать целиком (одна, первая не затирается).</summary>
    private static void KeepBroken()
    {
        try
        {
            string copy = Path.Combine(Folder, "sessions.unreadable.json");
            if (File.Exists(SessionsFile) && !File.Exists(copy)) File.Copy(SessionsFile, copy);
        }
        catch { }
    }

    /// <summary>
    /// Список для перезаписи файла. Если файл есть, но не прочитался совсем (заблокирован, испорчен и копия тоже), Load вернул бы
    /// пустой список — и запись новой сессии поверх него стёрла бы всю историю. Тогда запись отменяется с понятной причиной.
    /// </summary>
    private static List<GameSession> LoadForWrite()
    {
        var all = Load();
        if (all.Count == 0)
        {
            var info = new FileInfo(SessionsFile);
            if (info.Exists && info.Length > 16)
                throw new IOException(L.T("файл сессий сейчас не читается — чтобы не затереть историю, запись отложена"));
        }
        return all;
    }

    /// <summary>Разобрать сессии из текста JSON (для самопроверки чтения старых файлов).</summary>
    public static List<GameSession> Parse(string json) => JsonSerializer.Deserialize<List<GameSession>>(json, Json);
    public static string Serialize(List<GameSession> list) => JsonSerializer.Serialize(list, Json);

    /// <summary>Удалить из файла сессии, подходящие под условие. Возвращает, сколько удалено, и причину ошибки (null — всё в порядке).</summary>
    public static (int Removed, string Error) Remove(Func<GameSession, bool> match)
    {
        lock (AtomicFile.LockFor(SessionsFile))
        {
            try
            {
                var all = LoadForWrite();
                var gone = all.Where(s => match(s)).ToList();
                int removed = all.RemoveAll(s => match(s));
                if (removed > 0) AtomicFile.WriteAllText(SessionsFile, JsonSerializer.Serialize(all, Json));
                SessionRaw.Forget(gone);       // сессия удалена — её замеры тоже
                return (removed, null);
            }
            catch (Exception ex)
            {
                Log.Error("удаление сессий", ex);
                return (0, Services.Installer.Reason(ex));
            }
        }
    }

    /// <summary>
    /// Дописать сессию в файл. Возвращает null, если сессия на диске, иначе — причину (по ней окно не скажет «Сессия записана»:
    /// раньше ошибка уходила только в журнал, а после перезапуска отчёта не оказывалось).
    /// </summary>
    public static string Add(GameSession session) => Add(session, out _);

    internal static string Add(GameSession session, out IReadOnlyList<GameSession> updated)
    {
        updated = null;
        // Чтение и запись под одним замком: две сессии, закончившиеся одновременно (смена игры, выход), не теряют друг друга.
        lock (AtomicFile.LockFor(SessionsFile))
        {
            try
            {
                var all = LoadForWrite();
                all.Insert(0, session);
                if (all.Count > 200) all.RemoveRange(200, all.Count - 200);     // хватает на сводки за несколько недель
                AtomicFile.WriteAllText(SessionsFile, JsonSerializer.Serialize(all, Json));
                Health.Ok("Запись сессий");
                updated = all;
                return null;
            }
            catch (Exception ex)
            {
                Health.Fail("Запись сессий", L.F("сессия {0} не сохранена: {1}", session?.Game, ex.Message));
                return Services.Installer.Reason(ex);
            }
        }
    }
}

public class DiskState
{
    public string Health { get; set; } = "";
    public double ReadErrors { get; set; }
    public double Hours { get; set; }
    public DateTime Checked { get; set; }
}

public class AppSettings
{
    public bool AlertsEnabled { get; set; } = true;
    public bool CloseToTray { get; set; } = true;
    public bool TrayHintShown { get; set; }
    /// <summary>Измерять FPS в играх через PresentMon.</summary>
    public bool RecordFps { get; set; }
    // Сторож
    public DateTime LastWatch { get; set; } = DateTime.MinValue;
    public string LastWatchSummary { get; set; } = "";
    public List<string> KnownApplied { get; set; } = new();
    /// <summary>Состояние дисков на прошлой проверке сторожа (по имени диска).</summary>
    public Dictionary<string, DiskState> DiskStates { get; set; } = new();
    /// <summary>Сброшенные настройки, которые можно проверить вручную.</summary>
    public List<string> RevertedTweaks { get; set; } = new();
    /// <summary>Плановая очистка безопасных категорий раз в неделю.</summary>
    public bool AutoCleanWeekly { get; set; }
    public DateTime LastAutoClean { get; set; } = DateTime.MinValue;
    /// <summary>Первичный осмотр системы пройден (показывается при первом запуске).</summary>
    public bool FirstScanDone { get; set; }
    /// <summary>Игры, о рекомендациях для которых уже сообщалось у часов.</summary>
    public List<string> TuneNotified { get; set; } = new();
    /// <summary>Игры, добавленные вручную: программа узнаёт их при запуске и записывает, как найденные сама.</summary>
    public List<CustomGame> CustomGames { get; set; } = new();
    /// <summary>Настройки разделов вкладки «Система»: ключ вида «раздел.параметр» → значение строкой.</summary>
    public Dictionary<string, string> Values { get; set; } = new();

    /// <summary>
    /// Один замок на настройки для всех потоков: Save() и Set()/Get() из фоновых служб (память, вентиляторы, ввод, питание,
    /// обновления, сторож) шли одновременно, и «Collection was modified» посреди сохранения молча терял запись.
    /// Кто меняет списки и словари настроек не из окна — делает это под этим замком.
    /// </summary>
    public static readonly object SyncRoot = new();

    /// <summary>Выбранный язык интерфейса ("ru", "en" или пусто) — читается до запуска окна, прямо из файла настроек.</summary>
    public static string LanguageSetting() => StartupValue(L.SettingKey);

    /// <summary>
    /// Рисовать окна без видеокарты (WPF SoftwareOnly). Для ПК, где драйвер видеокарты рисует окно с ошибками: переключатели
    /// пропадают после наведения, картинки на плитках подменяются (жалоба 28.11.2026). Медленнее, но без сбоев отрисовки.
    /// </summary>
    public const string SoftwareRenderKey = "ui.software";

    /// <summary>Подсказка «Мало памяти для игры» при запуске игры (по умолчанию включена; идея из письма 29.11.2026 — выключать отдельно от остальных).</summary>
    public const string LowRamAlertKey = "alert.lowram";

    public static bool SoftwareRenderSetting() => StartupValue(SoftwareRenderKey) == "1"
                                                 || Environment.GetEnvironmentVariable("GTAOPTIMAZER_SOFTWARE_RENDER") == "1";

    /// <summary>Выбранная тема ("light", "dark" или пусто — как в Windows).</summary>
    public static string ThemeSetting() => StartupValue(Theme.SettingKey);

    /// <summary>Выбранный стиль оформления ("blueprint", "arcade", "sakura", "volcano", "orbit" или пусто — «Чертёж»).</summary>
    public static string StyleSetting() => StartupValue(Theme.StyleKey);

    private static AppSettings startupCopy;
    private static string StartupValue(string key)
    {
        try { return (startupCopy ??= Load()).Get(key); } catch { return ""; }
    }

    /// <summary>Копия списка добавленных вручную игр для фоновых потоков (библиотека игр).</summary>
    public static List<CustomGame> CurrentCustom() => GameDetector.CustomList();

    public string Get(string key, string fallback = "")
    {
        lock (SyncRoot) return Values != null && Values.TryGetValue(key, out var v) ? v : fallback;
    }
    public bool GetBool(string key, bool fallback = false) => Get(key, fallback ? "1" : "0") == "1";
    /// <summary>Записать значение (null — удалить). В файл попадёт после Save().</summary>
    public void Set(string key, string value)
    {
        lock (SyncRoot)
        {
            Values ??= new();
            if (value == null) Values.Remove(key); else Values[key] = value;
        }
    }
    public void SetBool(string key, bool value) => Set(key, value ? "1" : "0");

    private static string FilePath => Path.Combine(SessionStore.Folder, "settings.json");

    /// <summary>
    /// Настройки из файла, при его порче — из копии «.bak». Если не читаются оба, это пишется в журнал (испорченный файл
    /// откладывается рядом), а не подменяется молча настройками по умолчанию.
    /// </summary>
    public static AppSettings Load()
    {
        try
        {
            var s = AtomicFile.Read(FilePath, text => JsonSerializer.Deserialize<AppSettings>(text));
            if (s != null) { s.Values ??= new(); s.DiskStates ??= new(); s.CustomGames ??= new(); GameDetector.SetCustom(s.CustomGames); return s; }
            if (File.Exists(FilePath) || File.Exists(FilePath + ".bak"))
                Log.Error("settings.json и его копия не читаются — настройки по умолчанию (испорченный файл сохранён рядом)");
        }
        catch (Exception ex) { Log.Error("чтение настроек", ex); }
        return new AppSettings();
    }

    public void Save() => TrySave();

    internal bool TrySave()
    {
        lock (SyncRoot)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    // Снимок под замком: словари и списки копируются, сериализуется копия.
                    var copy = (AppSettings)MemberwiseClone();
                    copy.Values = Values != null ? new Dictionary<string, string>(Values) : new();
                    copy.DiskStates = DiskStates != null ? new Dictionary<string, DiskState>(DiskStates) : new();
                    copy.KnownApplied = KnownApplied?.ToList() ?? new();
                    copy.RevertedTweaks = RevertedTweaks?.ToList() ?? new();
                    copy.TuneNotified = TuneNotified?.ToList() ?? new();
                    copy.CustomGames = CustomGames?.Select(g => new CustomGame { Name = g.Name, Exe = g.Exe }).ToList() ?? new();
                    AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(copy));
                    return true;
                }
                catch (InvalidOperationException) when (attempt < 3) { Thread.Sleep(20); }   // список меняли без замка — ещё раз
                catch (Exception ex) { Log.Error("сохранение настроек", ex); return false; }
            }
        }
    }
}
