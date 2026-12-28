namespace GTAOptimazer.Services;

internal static class DiskSpace
{
    // На больших томах даже 5 % могут означать сотни свободных ГБ.
    // Для системного тома сохраняем минимальный запас под Windows независимо от процента.
    public static Severity Level(long free, long total, bool isSystem)
    {
        const long GiB = 1L << 30;
        if (total <= 0 || free < 0) return Severity.Info;
        double percent = 100.0 * free / total;
        if ((isSystem && free < 10 * GiB) || (percent < 10 && free < 20 * GiB))
            return Severity.Bad;
        return percent < 20 && free < 50 * GiB ? Severity.Warn : Severity.Ok;
    }
}
