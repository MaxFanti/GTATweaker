using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GTAOptimazer.Services;

// --feature-test AppUpdateChecks. Проверка ответов GitHub без сети и записи файлов.
internal static class AppUpdateChecks
{
    private sealed class Stub(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request.RequestUri));
        }
    }

    public static string SelfTest()
    {
        var lines = new List<string>();
        void Check(string title, bool ok) => lines.Add((ok ? "OK    " : "FAIL  ") + title);
        const string api = "https://api.github.com/repos/" + AppUpdates.Repository + "/releases/latest";
        const string tag = "v1.10.0";
        const string url = AppUpdates.ReleasesUrl + "/download/" + tag + "/GTATweaker-1.10.0";
        const string storage = "https://release-assets.githubusercontent.com/github-production-release-asset/42";
        string hash = new string('a', 64);
        string Json(string version = tag, bool draft = false, bool prerelease = false, string digest = "",
                    string download = url + ".exe", long size = 12345678) => JsonSerializer.Serialize(new
        {
            tag_name = version, draft, prerelease,
            assets = new[] { new { name = "GTATweaker-1.10.0.exe", state = "uploaded", size,
                digest = digest == "" ? "sha256:" + hash : digest, browser_download_url = download } }
        });
        UpdateInfo Run(string json, string sums = null, string redirect = storage, HttpStatusCode status = HttpStatusCode.OK,
                       CancellationToken token = default)
        {
            using var client = new HttpClient(new Stub(uri => uri.AbsoluteUri switch
            {
                api => new(status) { Content = new StringContent(json) },
                url + ".sha256" when sums != null => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(redirect) } },
                storage when sums != null => new(HttpStatusCode.OK) { Content = new StringContent(sums) },
                _ => throw new Exception("Неожиданный запрос " + uri.Host)
            }));
            return AppUpdates.CheckAsync(client, new Version(1, 9, 0), token).GetAwaiter().GetResult();
        }
        bool Rejected(Func<UpdateInfo> run)
        {
            try { run(); return false; }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException) { return true; }
        }

        Check("Номер версии совпадает с версией сборки", Version.Parse(AppUpdates.CurrentVersion).ToString(3)
            == typeof(AppUpdates).Assembly.GetName().Version.ToString(3));
        var next = Run(Json());
        Check("Версия 1.10 новее 1.9, ссылка и SHA-256 соответствуют EXE", next ==
            new UpdateInfo("1.10.0", AppUpdates.ReleasesUrl + "/tag/" + tag, url + ".exe", hash, 12345678));
        Check("Текущая и предыдущая версии не предлагаются", Run(Json("1.9.0.0")) == null && Run(Json("v1.8.9")) == null);
        Check("Черновики и предварительные версии пропускаются", Run(Json(draft: true)) == null && Run(Json(prerelease: true)) == null);
        Check("Посторонние символы в номере отклоняются", Rejected(() => Run(Json("v1.10.0/../x"))));
        Check("Ссылка на другой репозиторий отклоняется", Rejected(() => Run(Json(download: "https://github.com/other/app/x.exe"))));
        Check("Пустой или слишком большой файл отклоняется", Rejected(() => Run(Json(size: 0))) && Rejected(() => Run(Json(size: long.MaxValue))));
        Check("Ошибочная сумма не подменяется резервной", Rejected(() => Run(Json(digest: "sha256:zzz"))));
        string source = new string('b', 64) + "  GTATweaker-1.10.0-source.zip\r\n";
        string sums = source + hash.ToUpperInvariant() + "  GTATweaker-1.10.0.exe\r\n";
        string missing = Json(digest: null);
        Check("Из .sha256 берётся только сумма нужного EXE", Run(missing, sums) == next);
        Check("Отсутствующая и повторная строки EXE отклоняются", Rejected(() => Run(missing, source)) && Rejected(() => Run(missing, sums + sums)));
        Check("Перенаправления на чужой домен и HTTP блокируются до запроса",
            Rejected(() => Run(missing, sums, "https://github.com.example.com/x")) &&
            Rejected(() => Run(missing, sums, "http://objects.githubusercontent.com/x")));
        Check("Ошибки API и повреждённый ответ не означают, что обновлений нет", Rejected(() => Run("{"))
            && Rejected(() => Run("", status: HttpStatusCode.NotFound)) && Rejected(() => Run("", status: HttpStatusCode.TooManyRequests)));
        bool cancelled = false;
        try { Run(Json(), token: new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        Check("Закрытие окна отменяет проверку без сообщения об ошибке сети", cancelled);

        using var testKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string publicKey = Convert.ToBase64String(testKey.ExportSubjectPublicKeyInfo());
        string Sign(ECDsa key) => Convert.ToBase64String(key.SignData(Encoding.UTF8.GetBytes("GTATweaker\n1.10.0\n" + hash),
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        bool Valid(UpdateInfo update, string signature)
        {
            using var client = new HttpClient(new Stub(uri =>
            {
                if (uri.AbsoluteUri != url + ".exe.sig") throw new Exception("Запрошен другой файл вместо подписи");
                return signature == null ? new(HttpStatusCode.NotFound) : new(HttpStatusCode.OK) { Content = new StringContent(signature) };
            }));
            try
            {
                AppUpdates.VerifyUpdateSignatureAsync(client, update, publicKey, default).GetAwaiter().GetResult();
                return true;
            }
            catch (InvalidDataException) { return false; }
        }
        string signed = Sign(testKey);
        Check("Подпись ECDSA P-256 для нужной версии и суммы принимается", Valid(next, signed + "\r\n"));
        Check("Подпись другого ключа отклоняется", !Valid(next, Sign(otherKey)));
        Check("Подпись привязана к версии и SHA-256", !Valid(next with { Version = "1.10.1" }, signed)
            && !Valid(next with { Sha256 = new string('b', 64) }, signed));
        Check("Без подписи или при неверном формате обновление блокируется",
            !Valid(next, null) && !Valid(next, "???") && !Valid(next, "AAAA"));
        Check("Размер файла подписи ограничен 1 КБ", Valid(next, signed.PadRight(1024)) && !Valid(next, signed.PadRight(1025)));
        return string.Join(Environment.NewLine, lines);
    }
}
