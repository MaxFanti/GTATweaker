using System.Text.Json;
using System.Text.Json.Serialization;

namespace GTAOptimazer.Services;

internal sealed record LagPoint(DateTime At, double Fps = double.NaN, double PeakMs = double.NaN,
    bool Spike = false, double Gpu = double.NaN, double Vram = double.NaN, double Temp = double.NaN,
    bool Thermal = false, double Free = double.NaN, double Core = double.NaN, double Disk = double.NaN,
    double Io = double.NaN, double Ping = double.NaN, double BackgroundCpu = double.NaN)
{
    [JsonIgnore] public string Background { get; init; }
    [JsonIgnore] public string MemoryUsers { get; init; }
}

internal sealed record LagReport(LagPoint[] Points, string Reason, bool UniquePings = false);

/// <summary>One bounded GTA trace. No addresses, paths or process names on disk.</summary>
internal sealed partial class GtaLag
{
    internal const int Capacity = 600;
    private static readonly JsonSerializerOptions Json = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    private static string FileName => Path.Combine(SessionStore.Folder, "gta-lag.json");
    private readonly Queue<LagPoint> samples = new();
    private ProcessActivity activity;
    private FpsCapture capture;
    private int session, pid;
    private long cursor, lastTick, lastReply;
    private long nextMemoryCheck;
    private Task<string> memoryCheck;
    private string reason;
    private LagReport saved;
    public bool Active => pid > 0;
    public bool Focused => lastTick > 0;
    public bool SaveFailed { get; private set; }
    public int Revision { get; private set; }

    internal static bool IsGame(string image)
    {
        string id = image?.ToLowerInvariant() ?? "";
        return id is "gta5" or "gta5_enhanced" or "fivem_gtaprocess"
            || id.StartsWith("fivem_b", StringComparison.Ordinal) && id.EndsWith("_gtaprocess", StringComparison.Ordinal);
    }

    private static LagReport Decode(string json)
    {
        var report = JsonSerializer.Deserialize<LagReport>(json, Json);
        if (report?.Points is not { Length: > 0 and <= Capacity } points || !points.All(p => p != null &&
            (double.IsNaN(p.Fps) ? !p.Spike && double.IsNaN(p.PeakMs) :
                double.IsFinite(p.Fps) && p.Fps > 0 && p.PeakMs is > 0 and < 1000 && (!p.Spike || p.PeakMs >= 50))))
            return null;
        // Старые отчёты не различали повторное чтение и второй ответ с тем же значением.
        // Для выводов о задержке берём только независимые замеры.
        if (!report.UniquePings)
            for (int i = 0; i < points.Length; i++) points[i] = points[i] with { Ping = double.NaN };
        return report;
    }

    public LagReport Report()
    {
        if (Active) return new(samples.ToArray(), reason, true);
        if (saved == null)
        {
            try { saved = AtomicFile.Read(FileName, Decode); }
            catch (Exception ex) { Log.Error("чтение диагностики GTA", ex); }
            saved ??= new([], "");
        }
        return saved;
    }

    public void Finish()
    {
        if (!Active) return;
        activity?.Dispose();
        activity = null;
        memoryCheck = null;
        nextMemoryCheck = 0;
        capture = null;
        lastTick = lastReply = cursor = pid = 0;
        Revision++;
        if (samples.Count == 0) return;
        saved = new(samples.ToArray(), reason, true);
        samples.Clear();
        SaveFailed = false;
        try { AtomicFile.WriteAllText(FileName, JsonSerializer.Serialize(saved, Json)); }
        catch (Exception ex) { SaveFailed = true; Log.Error("запись диагностики GTA", ex); }
    }

    public void Update(SessionRecorder recorder, Metrics metrics, GpuSample gpu, double total, double avail)
    {
        if (Active && (!recorder.IsRecording || session != recorder.SessionNo || pid != recorder.GamePid)) Finish();
        if (!recorder.IsRecording) return;
        var feed = recorder.LiveFeed();
        if (!IsGame(feed.Image)) return;
        if (!Active)
        {
            session = recorder.SessionNo;
            pid = feed.Pid;
            Revision++;
        }
        var now = Environment.TickCount64;
        bool focused = SessionCulprits.ForegroundPid() == pid;
        bool continuous = lastTick > 0 && now - lastTick < 3500;
        if (Focused != focused || reason != feed.NoFps) Revision++;
        lastTick = focused ? now : 0;
        if (capture != feed.Frames)
        {
            capture = feed.Frames;
            cursor = 0;
            continuous = false;
        }
        reason = feed.NoFps;
        float[] frames = capture?.TakeInterval(ref cursor, focused && continuous) ?? [];
        double ping = TakePing(feed.ServerReply, now, ref lastReply);
        if (!focused) return;

        var extra = metrics.ReadExtra();
        double io = double.NaN;
        ProcShot bg = default;
        if (reason != "cautious")
        {
            activity ??= new ProcessActivity();
            bg = activity.Sample(pid, feed.Image, out io).OrderByDescending(p => p.Cpu).FirstOrDefault();
        }
        // The first counter differences after Alt+Tab include desktop activity.
        if (!continuous) return;
        // Expensive process enumeration stays off the UI thread, only during RAM pressure.
        string memoryUsers = null;
        if (total > 0 && avail < 1.5 && reason != "cautious")
        {
            if (memoryCheck?.IsCompletedSuccessfully == true && now < nextMemoryCheck)
                memoryUsers = memoryCheck.Result;
            if (now >= nextMemoryCheck && memoryCheck?.IsCompleted != false)
            {
                int exclude = pid;
                nextMemoryCheck = now + 30000;
                memoryCheck = Task.Run(() =>
                {
                    try { return ProcessMemory.Describe(ProcessMemory.Top(3, exclude)); }
                    catch (Exception ex) { Log.Error("память во время GTA", ex); return ""; }
                });
            }
        }
        var point = Measure(frames, DateTime.Now) with
        {
            Gpu = gpu?.Load ?? double.NaN,
            Vram = gpu?.MemTotal > 0 ? 100 * gpu.MemUsed / gpu.MemTotal : double.NaN,
            Temp = gpu?.Temp ?? double.NaN, Thermal = gpu?.LimitThermal == true,
            Free = total > 0 ? avail : double.NaN, MemoryUsers = memoryUsers,
            Core = extra.MaxCore, Disk = extra.DiskBusy, Io = io,
            Background = bg.Name, BackgroundCpu = bg.Name == null ? double.NaN : bg.Cpu,
            Ping = ping
        };
        if (samples.Count == Capacity) samples.Dequeue();
        samples.Enqueue(point);
        Revision++;
    }

    private static double TakePing((double Ms, long At) reply, long now, ref long last)
    {
        if (reply.At <= last || reply.At > now) return double.NaN;
        last = reply.At;
        return now - reply.At < 3500 && double.IsFinite(reply.Ms) && reply.Ms > 0 ? reply.Ms : double.NaN;
    }

    internal static LagPoint Measure(float[] frames, DateTime at)
    {
        // Reject incomplete batches and loading pauses. A spike is a candidate, not proof.
        if (frames.Length < 5) return new(at);
        Array.Sort(frames);
        double ms = frames.Sum(f => (double)f);
        if (!double.IsFinite(ms) || ms < 400 || ms > 3500 || frames[0] <= 0 || frames[^1] >= 1000) return new(at);
        return new(at, 1000 * frames.Length / ms, frames[^1],
            frames[^1] >= Math.Max(50, 3 * frames[frames.Length / 2]));
    }
}
