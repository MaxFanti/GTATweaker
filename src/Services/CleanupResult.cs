namespace GTAOptimazer.Services;

internal sealed class CleanupSkippedException(string reason, GameNotice notice = null) : Exception(reason)
{
    public GameNotice Notice { get; } = notice;
}

internal sealed record CleanupResult(string Title, long Bytes, string Message, bool Complete, GameNotice Notice = null)
{
    internal static CleanupResult Run(CleanItem item)
    {
        try
        {
            long bytes = item.Clean();
            if (bytes <= 0)
                return new(item.TitleText, 0, "Ничего не удалено. Файлы заняты, недоступны или уже удалены.", false);
            bool partial = bytes < item.Bytes;
            return new(item.TitleText, bytes, $"Удалено {Fmt.Size(bytes)}" + (partial ? ". Меньше, чем при поиске. Часть файлов могла быть занята." : ""), !partial);
        }
        catch (CleanupSkippedException ex) { return new(item.TitleText, 0, "Пропущено. " + ex.Message, false, ex.Notice); }
        catch (Exception ex) { return new(item.TitleText, 0, "Не удалось очистить. " + ex.Message, false); }
    }

    internal static string Heading(IReadOnlyCollection<CleanupResult> results) =>
        results.All(r => r.Complete) ? "Очистка завершена"
        : results.Any(r => r.Bytes > 0) ? "Часть файлов удалена" : "Нет подтверждённых удалений";

    internal static string SpaceChange(string drive, long? before, long? after)
    {
        if (after - before is not long delta) return "Не удалось определить изменение свободного места.";
        string change = delta == 0 ? "не изменилось" : (delta > 0 ? "увеличилось на " : "уменьшилось на ") + Fmt.Size(Math.Abs(delta));
        return $"Свободное место на диске {drive}: {change}. Здесь учтены изменения от всех программ.";
    }
}
