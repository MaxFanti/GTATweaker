namespace GTAOptimazer.Services;

/// <summary>Сводка для «Здоровья ПК» и панелей памяти. Без имён файлов, процессов и адресов.</summary>
internal sealed class ResourceSummary
{
    private long lastTick = -1, measuredMs;
    private double free1, free2, minFree = double.PositiveInfinity;
    private int gpuCount, tempCount, hotCount;
    private double sumGpu, peakGpu, sumTemp, peakTemp;

    internal void Track(long now, bool focused, GpuSample gpu, double total, double avail)
    {
        // После сворачивания, сна или остановки таймера начинаем серию заново.
        long elapsed = now - lastTick;
        if (lastTick < 0 || elapsed is <= 0 or >= 3500 || !focused) free1 = free2 = 0;
        if (lastTick >= 0 && elapsed is > 0 and < 3500) measuredMs += elapsed;
        lastTick = now;
        if (!focused) return;

        // Одно кратковременное падение свободной памяти на загрузке не влияет на оценку.
        double free = avail > 0 && avail <= total ? avail : 0;
        if (free1 > 0 && free2 > 0 && free > 0)
            minFree = Math.Min(minFree, Math.Max(free, Math.Max(free1, free2)));
        (free2, free1) = (free1, free);
        if (gpu?.Load is >= 0 and <= 100)
        {
            gpuCount++;
            sumGpu += gpu.Load;
            peakGpu = Math.Max(peakGpu, gpu.Load);
        }
        if (gpu?.Temp is > 0 and < 150)
        {
            tempCount++;
            sumTemp += gpu.Temp;
            peakTemp = Math.Max(peakTemp, gpu.Temp);
            if (gpu.Temp >= SessionAnalysis.HotMaxTempC(LaptopCheck.Applies)) hotCount++;
        }
    }

    internal GameSession Build(DateTime start, DateTime end, bool gta)
    {
        double seconds = lastTick < 0 ? (end - start).TotalSeconds : measuredMs / 1000.0;
        if (seconds < 60) return null;
        return new GameSession
        {
            Game = gta ? "GTA V" : "Другая игра",
            Start = start, End = end, Seconds = seconds,
            MinRamGb = double.IsFinite(minFree) ? minFree : 0,
            AvgGpu = gpuCount > 0 ? sumGpu / gpuCount : 0, MaxGpu = peakGpu,
            AvgTemp = tempCount > 0 ? sumTemp / tempCount : 0, MaxTemp = peakTemp,
            HotSamplePct = tempCount >= 10 ? 100.0 * hotCount / tempCount : 0
        };
    }
}
