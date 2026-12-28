namespace GTAOptimazer.Services;

/// <summary>Имя фиксируется при проверке, даже если игра успеет закрыться до показа.</summary>
internal sealed record GameNotice(string Game, string Reason)
{
    public string Heading => string.IsNullOrWhiteSpace(Game) ? "Игра запущена" : $"Запущена игра «{Game}»";
    public string Message => $"{Heading}. {Reason}";

    public static string CurrentGame
    {
        get
        {
            var (playing, name, _) = GameHooks.Snapshot();
            return playing ? name : null;
        }
    }
}
