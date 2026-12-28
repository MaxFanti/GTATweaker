using GTAOptimazer.Services;

namespace GTAOptimazer;

public partial class MainWindow
{
    private volatile IReadOnlyList<GameEntry> installedGames = Array.Empty<GameEntry>();
    private int installedGamesRevision;

    private void InitGameDetection()
    {
        GameDetector.SetCustom(settings.CustomGames);
        CautiousMode.UseSettings(settings);
        GameFinder.UseSettings(settings);
        GameFinder.Changed += () => OnUi(() =>
        {
            if (!GameFinder.Scanning) RefreshInstalledGames();
        });
        RefreshInstalledGames();
    }

    private async void RefreshInstalledGames()
    {
        int revision = ++installedGamesRevision;
        try
        {
            var games = await Task.Run(GameLibrary.Load);
            if (revision == installedGamesRevision) installedGames = games;
        }
        catch (Exception ex) { Log.Error("список установленных игр", ex); }
    }
}
