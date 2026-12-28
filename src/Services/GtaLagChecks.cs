using System.Text.Json;

namespace GTAOptimazer.Services;

internal sealed partial class GtaLag
{
    // --feature-test GtaLag <file>
    public static string SelfTest()
    {
        var lines = new List<string>();
        void Check(string title, bool ok) => lines.Add((ok ? "OK    " : "FAIL  ") + title);
        Check("Только GTA и игровые процессы FiveM", IsGame("GTA5") && IsGame("GTA5_Enhanced") &&
            IsGame("FiveM_b3095_GTAProcess") && !IsGame("GTAVLauncher") && !IsGame("GTA5_BE") && !IsGame("FiveM"));
        var at = new DateTime(2026, 1, 1, 15, 0, 0);
        var normal = Measure(Enumerable.Repeat(10f, 150).ToArray(), at);
        var slow = Measure([..Enumerable.Repeat(10f, 135), 150f], at);
        Check("Ровные кадры", normal.Fps == 100 && !normal.Spike);
        Check("Кадр 150 мс", slow.Spike && slow.PeakMs == 150);
        Check("Загрузка и неполные данные", double.IsNaN(Measure([10,10,10,10,3000], at).Fps)
            && double.IsNaN(Measure([], at).Fps));
        var cap = new FpsCapture { LiveOnly = true };
        cap.Feed("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents");
        long position = 0;
        for (int i = 1; i <= 300; i++)
        {
            cap.Feed(FormattableString.Invariant($"GTA5.exe,1234,0x1,DXGI,0,0,0,{i/100.0:0.000},0.5,10.000"));
            if (i == 150) Check("Отброшено окно после Alt+Tab", cap.TakeInterval(ref position, false).Length == 0);
        }
        Check("Новые кадры только один раз", cap.TakeInterval(ref position, true).Length == 150 &&
            cap.TakeInterval(ref position, true).Length == 0);
        var data = Enumerable.Repeat(normal, 24).ToArray();
        LagFinding[] With(LagPoint point) => Analyze([..data, point, point, point]);
        Check("Нет ложного вывода без датчиков", Analyze(data).Length == 0);
        Check("Мало данных", Analyze([slow, slow]).Length == 0);
        Check("Пики без причины", With(slow).Single().Guide == Frames);
        Check("CPU без GPU неизвестен", With(slow with { Core = 100 }).All(x => x.Guide != Cpu));
        Check("CPU и запас GPU", With(slow with { Core = 100, Gpu = 70 }).Single().Guide == Cpu);
        Check("Пропуски GPU не доказывают связь с пиками", With(slow with { Gpu = 99 }).Single() is { Overlaps: 3, Confidence: "Стоит проверить" });
        LagFinding CompareGpu(int steady, double load) => Analyze([..data.Select((p, i) => i < steady ? p with {Gpu = load} : p),
            ..Enumerable.Repeat(slow with { Gpu = 99 }, 3)]).Single();
        Check("Повторные пики на фоне ровной загрузки GPU", CompareGpu(24, 70).Confidence == "Вероятная связь");
        Check("Недостаточно контрольных замеров GPU", CompareGpu(4, 70).Confidence == "Стоит проверить");
        Check("Высокая нагрузка на GPU и без пиков", CompareGpu(24, 99).Confidence == "Стоит проверить");
        Check("Для сравнения CPU требуются оба датчика", Analyze([..data.Select(p => p with { Core = 50 }),
            ..Enumerable.Repeat(slow with { Core = 100, Gpu = 75 }, 3)]).Single().Confidence == "Стоит проверить");
        Check("Фоновая нагрузка без связи", Analyze(data.Select(p => p with {Gpu = 99}).ToArray()).Single().Confidence == "Стоит проверить");
        Check("Высокая температура сама по себе", With(slow with { Temp = 85 }).All(x => x.Guide != Heat));
        Check("Сигнал драйвера", With(slow with { Temp = 85, Thermal = true }).Single().Guide == Heat);
        Check("Диск и операции игры", With(slow with { Disk = 100, Io = 44 }).Single().Guide == Drive &&
            With(slow with { Disk = 100 }).All(x => x.Guide != Drive));
        Check("ОЗУ и VRAM", With(slow with { Free = 0.6, Vram = 98 }).Length == 2);
        Check("Сеть при ровном FPS", Analyze(data.Select((p,i) => p with { Ping = i % 4 == 0 ? 150 : 32 }).ToArray()).Single().Guide == Net);
        long response = 0;
        var network = data.Select((p,i) => p with { Ping = i < 10 ? 30 : TakePing((150, 1000), 1100, ref response) }).ToArray();
        Check("Один медленный ответ учтён один раз", network.Count(p => p.Ping == 150) == 1 && Analyze(network).Length == 0);
        network[^1] = normal with { Ping = TakePing((150, 3100), 3200, ref response) };
        Check("Два независимых медленных ответа с одинаковым пингом", Analyze(network).Single().Guide == Net);
        Check("Устаревший ответ не записан после паузы", double.IsNaN(TakePing((100, 5100), 9000, ref response)));
        Check("Интервалы без кадров не повышают уверенность",
            Analyze([..Enumerable.Repeat(new LagPoint(at), 20), ..Enumerable.Repeat(slow with { Gpu = 99 }, 3)]).Single().Confidence == "Стоит проверить");
        Check("Приложения при нехватке ОЗУ", With(slow with { Free = 0.6, MemoryUsers = "App 2 GB" }).Single().Evidence.Contains("App 2 GB"));
        var trace = new LagReport([slow with { Background = "PrivateApp", BackgroundCpu = 34, MemoryUsers = "PrivateApp" }], "");
        string json = JsonSerializer.Serialize(trace, Json);
        Check("Сохранение без имён процессов", !json.Contains("PrivateApp") && Decode(json).Points.Single() is { Spike: true, Background: null });
        string OldPing(bool unique) => JsonSerializer.Serialize(new LagReport([slow with { Ping = 98 }], "", unique), Json);
        Check("Пинг из старых отчётов без меток времени не учитывается", double.IsNaN(Decode(OldPing(false)).Points.Single().Ping)
            && Decode(OldPing(true)).Points.Single().Ping == 98);
        Check("Неверные пики не попадают в график", Decode(JsonSerializer.Serialize(new LagReport([new(at, Spike:true, PeakMs:88)], ""), Json)) == null);
        Check("Измерение кадров по выбору пользователя", !new AppSettings().RecordFps &&
            JsonSerializer.Deserialize<AppSettings>("{\"RecordFps\":true}").RecordFps &&
            !JsonSerializer.Deserialize<AppSettings>("{\"RecordFps\":false}").RecordFps);
        CheckRecording(Check);
        Check("Справочник", Guides.All(g => new Uri(g.Url).Scheme == "https"));
        return string.Join(Environment.NewLine, lines);
    }

    private static void CheckRecording(Action<string, bool> check)
    {
        string previous = Environment.GetEnvironmentVariable("GTAOPTIMAZER_DATA");
        var folder = Directory.CreateTempSubdirectory("GTATweaker-sessions-");
        int starts = 0;
        var recorder = new SessionRecorder((_, _) =>
        {
            starts++;
            return (new FpsCapture { LiveOnly = true }, null);
        });
        try
        {
            Environment.SetEnvironmentVariable("GTAOPTIMAZER_DATA", folder.FullName);
            var game = new DetectedGame { Name = "PrivateGame", Pid = 1234567, Path = @"D:\PrivateFolder\GTA5.exe" };
            string exe = FpsCapture.Extract(folder.FullName);
            long expected = new FileInfo(exe).Length;
            File.WriteAllText(exe, "broken");
            check("Повреждённая копия PresentMon заменяется встроенной без запуска",
                expected > 100 && new FileInfo(FpsCapture.Extract(folder.FullName)).Length == expected);
            recorder.Update(game, 15);
            check("До согласия захвата кадров нет", recorder.LiveFeed() is { Frames: null, NoFps: "off" } && starts == 0);
            recorder.RecordFps = true;
            recorder.RecordFps = true;
            check("Замер начинается без перезапуска игры", recorder.LiveFeed().Frames != null && starts == 1);
            recorder.RecordFps = false;
            check("Замер прекращается в том же сеансе", recorder.LiveFeed() is { Frames: null, NoFps: "off" });

            IReadOnlyList<GameSession> published = null;
            recorder.SummarySaved += list => published = list;
            var gpu = new GpuSample { Load = 72, Temp = 70 };
            for (int i = 0; i <= 560; i++)
            {
                gpu.Temp = i == 40 ? 98 : 70;
                recorder.Resources.Track(i * 1500L, i >= 5, gpu, 16, i < 5 || i == 17 ? 0.1 : 2);
            }
            recorder.Stop();
            var loaded = SessionStore.Load().Single();
            check("Сводка попадает в историю и видна при пересчёте здоровья", published?.Count == 1 && loaded.Seconds == 840 &&
                HealthScore.Compute([], published, DateTime.Now).Games == 1 && Pagefile.Summarize(published).Sessions == 1);
            check("Провал памяти при переключении окон и одиночный пик температуры не искажают выводы",
                loaded.MinRamGb == 2 && !SessionAnalysis.HotGame(loaded) && loaded.MaxTemp == 98 && loaded.AvgGpu == 72);
            check("Сводка не содержит путь или пользовательское имя игры", loaded.Game == "GTA V" &&
                !File.ReadAllText(Path.Combine(folder.FullName, "sessions.json")).Contains("Private"));

            recorder.Update(new DetectedGame { Name = "VALORANT", Pid = 1234568, Path = @"D:\PrivateFolder\VALORANT.exe" }, 0);
            recorder.RecordFps = true;
            check("Осторожный режим не даёт запустить захват", recorder.LiveFeed() is { Frames: null, NoFps: "cautious" } && starts == 1);
            recorder.Stop();
            check("Короткий запуск не засоряет историю", SessionStore.Load().Count == 1);
            var failure = new SessionRecorder((_, _) => (null, null)) { RecordFps = true };
            failure.Update(game, 0);
            check("Ошибку запуска захвата можно отличить от отключённой опции", failure.LiveFeed().NoFps == "failed");
            failure.Stop();
        }
        finally
        {
            recorder.Stop();
            Environment.SetEnvironmentVariable("GTAOPTIMAZER_DATA", previous);
            try { folder.Delete(true); } catch { }
        }
    }
}
