namespace GTAOptimazer.Services;

internal sealed record GtaTarget(bool IsMajestic, string FileName)
{
    internal string Id => IsMajestic ? "majestic" : "legacy";
    internal string Title => IsMajestic ? "Majestic RP" : "GTA V Legacy";
}

// В настройках приложения хранится только выбор игры. Пути берём из известных папок Windows.
internal sealed class GtaTargets(string documents, string roaming)
{
    internal static GtaTargets Local { get; } = new(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify));

    internal GtaTarget Legacy { get; } = new(false,
        Path.Combine(documents, "Rockstar Games", "GTA V", "settings.xml"));
    internal GtaTarget Majestic { get; } = new(true,
        Path.Combine(roaming, "majestic-launcher", "Multiplayer", "profile", "settings.xml"));

    // У Majestic может одновременно существовать и обычный XML в «Документах».
    // Не меняем явный выбор, даже если файл пропал и требуется восстановление.
    internal GtaTarget Initial(string saved)
    {
        if (saved == Legacy.Id) return Legacy;
        if (saved == Majestic.Id || File.Exists(Majestic.FileName)) return Majestic;
        if (!File.Exists(Legacy.FileName) && !File.Exists(GtaProfile.Backup(Legacy.FileName))
            && File.Exists(GtaProfile.Backup(Majestic.FileName))) return Majestic;
        return Legacy;
    }
}
