namespace GTAOptimazer.Services;

internal static class DiskSpace
{
    private const long GiB = 1L << 30;
    internal const long WarningLimit = 15 * GiB;

    public static Severity Level(long free, long total)
    {
        if (total <= 0 || free < 0) return Severity.Info;
        if (free < 10 * GiB) return Severity.Bad;
        return free < WarningLimit ? Severity.Warn : Severity.Ok;
    }

    public static List<ScanVolume> FixedVolumes()
    {
        var volumes = new List<ScanVolume>();
        string system = DiskCheck.SystemLetter;
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                string letter = drive.Name[..1].ToUpperInvariant();
                volumes.Add(new ScanVolume { Letter = letter, IsSystem = letter == system,
                    Total = drive.TotalSize, Free = drive.AvailableFreeSpace });
            }
            // Заблокированный или отключённый во время опроса том не мешает проверить остальные.
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return volumes;
    }
}
