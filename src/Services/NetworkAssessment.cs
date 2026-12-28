using GTAOptimazer.Panels;
using Stats = (double Last, double Avg, double Jitter, double LossPct, int Count);

namespace GTAOptimazer.Services;

// Сравниваем два адреса. По одному внешнему узлу нельзя определить причину потерь или оценить игровой сервер.
internal record NetworkAssessment(string Title, string Detail, string Badge, PkKind Kind,
    RouteLevel Router, string RouterHint, RouteLevel Internet, string InternetHint)
{
    internal static NetworkAssessment Evaluate(Stats internet, Stats router)
    {
        static bool Silent(Stats s) => !double.IsFinite(s.Avg);
        static string Loss(Stats s) => s.LossPct > 0 ? $"потери {s.LossPct:0.0} %" : "без потерь";
        static string Summary(Stats s) => s.Count < 5 ? "мало данных" : Silent(s) ? "нет ответа"
            : double.IsFinite(s.Jitter) ? $"{Loss(s)} · разброс {s.Jitter:0.0} мс" : Loss(s);
        static RouteLevel Level(Stats s, bool local)
        {
            if (s.Count < 5 || local && Silent(s)) return RouteLevel.Wait;
            if (Silent(s) || s.LossPct >= 2) return RouteLevel.Bad;
            if (s.LossPct > 0 || s.Jitter >= (local ? 8 : 12) || local && s.Avg >= 15) return RouteLevel.Warn;
            return RouteLevel.Ok;
        }

        RouteLevel r = Level(router, true), i = Level(internet, false);
        NetworkAssessment Result(string title, string detail, string badge, PkKind kind) =>
            new(title, detail, badge, kind, r, Summary(router), i, Summary(internet));

        if (internet.Count < 5)
            return Result("Измеряем задержку", "Для первого результата нужно пять замеров.", "идёт замер", PkKind.Accent);

        string local = router.Count < 5 ? "Мало данных о роутере." : Silent(router)
            ? "Роутер не отвечает на пинг. Некоторые модели блокируют такие запросы."
            : $"До роутера в среднем {router.Avg:0.#} мс, {Summary(router)}.";
        if (Silent(internet))
            return Result("Нет ответа от внешнего узла", local + " Проверьте подключение и доступность сайтов.", "нет ответа", PkKind.Bad);

        string remote = $"До внешнего узла в среднем {internet.Avg:0.#} мс, {Summary(internet)}.";
        if (r is RouteLevel.Warn or RouteLevel.Bad)
            return Result("Проверьте связь с роутером", $"{local} {remote} Повторите замер по кабелю.",
                router.LossPct > 0 ? Loss(router) + " до роутера" : $"пинг {router.Avg:0.#} мс до роутера",
                r == RouteLevel.Bad ? PkKind.Bad : PkKind.Warn);

        if (i is RouteLevel.Warn or RouteLevel.Bad)
        {
            bool rareLoss = internet.LossPct is > 0 and < 2 && internet.Jitter < 12;
            string title = rareLoss ? "Единичные потери" : "Связь с внешним узлом нестабильна";
            return Result(title, $"{remote} {local} " + (r == RouteLevel.Wait ? "Место потерь или задержки определить нельзя." : "Сравните с другим адресом."),
                internet.LossPct > 0 ? Loss(internet) : $"разброс {internet.Jitter:0.0} мс",
                i == RouteLevel.Bad ? PkKind.Bad : PkKind.Warn);
        }

        return Result("Нет потерь до внешнего узла", $"{remote} {local} Путь до игрового сервера может отличаться.",
            "без потерь · замер раз в 2 с", PkKind.Good);
    }
}
