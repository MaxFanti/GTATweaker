using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GTAOptimazer.Services;

internal sealed record UpdateInfo(string Version, string Url, string DownloadUrl, string Sha256, long Size);

/// <summary>Обновления автономного EXE. Адреса строятся из имени проекта и проверенного номера выпуска.</summary>
internal static class AppUpdates
{
    public const string Repository = "MaxFanti/GTATweaker";
    public const string ReleasesUrl = "https://github.com/" + Repository + "/releases";
    public static string CurrentVersion => Installer.Version;

    private const string LatestUrl = "https://api.github.com/repos/" + Repository + "/releases/latest";
    private const string UpdatePublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE4/6QPo9v5+0Ao0Z+NXP15kMQv6KPq2AvpJBucAJvh1FvdYs9vJAs6CabUY8kTcFQKF5NzQ7wKFpIoQlg1CeJRg==";
    private const string BadHash = "У выпуска нет корректной контрольной суммы SHA-256.";
    private static readonly HttpClient Http = CreateClient();
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private sealed record Release(string TagName, bool? Draft, bool? Prerelease, Asset[] Assets);
    private sealed record Asset(string Name, string State, string BrowserDownloadUrl, long Size, string Digest);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GTATweaker/" + CurrentVersion);
        return client;
    }

    public static Task<UpdateInfo> CheckAsync(CancellationToken token) =>
        CheckAsync(Http, Version.Parse(CurrentVersion), token);

    // В самопроверке вместо GitHub отвечает HttpMessageHandler без доступа к сети.
    internal static async Task<UpdateInfo> CheckAsync(HttpClient client, Version installed, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var ct = timeout.Token;
        try
        {
            using var response = await client.GetAsync(LatestUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new InvalidOperationException("На GitHub пока нет доступных выпусков GTATweaker.");
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new InvalidOperationException("GitHub ограничил запросы. Повторите позже или откройте «Другие версии».");
            if (response.StatusCode != HttpStatusCode.OK)
                throw new InvalidOperationException("GitHub временно недоступен. Повторите проверку позже.");

            var data = await ReadSmallAsync(response, 1024 * 1024, ct).ConfigureAwait(false);
            var release = JsonSerializer.Deserialize<Release>(data, Json);
            if (release?.TagName == null || release.Draft == null || release.Prerelease == null) throw new JsonException();
            if (release.Draft.Value || release.Prerelease.Value) return null;

            string tag = release.TagName;
            string number = tag.StartsWith('v') || tag.StartsWith('V') ? tag[1..] : tag;
            if (!Version.TryParse(number, out var version) || version.Build < 0 || version.ToString() != number)
                throw new InvalidDataException("У последнего выпуска на GitHub неверный номер версии.");
            if (Full(version) <= Full(installed)) return null;

            string file = $"GTATweaker-{number}.exe";
            string url = $"{ReleasesUrl}/download/{tag}/{file}";
            var asset = release.Assets?.FirstOrDefault(a => a?.Name == file);
            if (asset?.State != "uploaded" || asset.BrowserDownloadUrl != url || asset.Size is <= 0 or > 512 * 1024 * 1024)
                throw new InvalidDataException("Файл GTATweaker для Windows пока недоступен. Повторите позже.");

            string hash;
            if (string.IsNullOrEmpty(asset.Digest))
            {
                // Формат build.ps1: GTATweaker-X.Y.Z.sha256 содержит строки для EXE и архива исходников.
                using var sums = await OpenAssetAsync(client, Path.ChangeExtension(url, ".sha256"), ct).ConfigureAwait(false);
                var bytes = await ReadSmallAsync(sums, 16 * 1024, ct).ConfigureAwait(false);
                var matches = Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF').Split('\n')
                    .Select(line => line.Split((char[])null, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    .Where(parts => parts.Length == 2 && (parts[1] == file || parts[1] == "*" + file)).ToArray();
                if (matches.Length != 1) throw new InvalidDataException(BadHash);
                hash = matches[0][0];
            }
            else if (asset.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                hash = asset.Digest[7..];
            else throw new InvalidDataException(BadHash);
            if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) throw new InvalidDataException(BadHash);
            return new UpdateInfo(number, $"{ReleasesUrl}/tag/{tag}", url, hash.ToLowerInvariant(), asset.Size);
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("GitHub долго не отвечает. Повторите проверку позже.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("Не удалось связаться с GitHub. Проверьте подключение к интернету.", ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Не удалось прочитать сведения о выпуске на GitHub.", ex);
        }
    }

    private static Version Full(Version v) => new(v.Major, v.Minor, v.Build, Math.Max(0, v.Revision));

    private static async Task<byte[]> ReadSmallAsync(HttpResponseMessage response, int limit, CancellationToken token)
    {
        await response.Content.LoadIntoBufferAsync(limit, token).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
    }

    // Подпись версии и хеша проверяется до загрузки EXE. Сам EXE затем сверяется с этим хешем.
    internal static async Task VerifyUpdateSignatureAsync(UpdateInfo update, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await VerifyUpdateSignatureAsync(Http, update, UpdatePublicKey, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("GitHub не ответил вовремя. Повторите загрузку позже.", ex);
        }
    }

    internal static async Task VerifyUpdateSignatureAsync(HttpClient client, UpdateInfo update, string publicKey, CancellationToken token)
    {
        byte[] bytes;
        try
        {
            using var response = await OpenAssetAsync(client, update.DownloadUrl + ".sig", token).ConfigureAwait(false);
            bytes = await ReadSmallAsync(response, 1024, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException)
        {
            throw new InvalidDataException("Не удалось получить подпись обновления с GitHub. Загрузка остановлена.", ex);
        }

        const string invalid = "Подпись обновления недействительна. Загрузка остановлена.";
        try
        {
            byte[] signature = Convert.FromBase64String(Encoding.ASCII.GetString(bytes));
            byte[] spki = Convert.FromBase64String(publicKey);
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(spki, out int consumed);
            byte[] message = Encoding.UTF8.GetBytes($"GTATweaker\n{update.Version}\n{update.Sha256.ToLowerInvariant()}");
            if (consumed != spki.Length || key.ExportParameters(false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value ||
                signature.Length != 64 || !key.VerifyData(message, signature, HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                throw new InvalidDataException(invalid);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            throw new InvalidDataException(invalid, ex);
        }
    }

    // Вызывающий код закрывает ответ после чтения потока и ограничивает общее время скачивания.
    public static Task<HttpResponseMessage> OpenAssetAsync(string url, CancellationToken token) =>
        OpenAssetAsync(Http, url, token);

    private static async Task<HttpResponseMessage> OpenAssetAsync(HttpClient client, string url, CancellationToken token)
    {
        var uri = new Uri(url, UriKind.Absolute);
        for (int hop = 0; hop <= 4; hop++)
        {
            bool official = uri.Host == "github.com" && uri.AbsolutePath.StartsWith($"/{Repository}/releases/download/", StringComparison.Ordinal);
            bool storage = hop > 0 && uri.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com";
            if ((!official && !storage) || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo != "")
                throw new InvalidDataException("Адрес файла ведёт за пределы GitHub. Загрузка остановлена.");

            var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;
            using (response)
            {
                if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) ||
                    response.Headers.Location is not Uri location || !Uri.TryCreate(uri, location, out uri))
                    throw new InvalidDataException("Файл выпуска недоступен на GitHub. Повторите позже.");
            }
        }
        throw new InvalidDataException("Слишком много перенаправлений при загрузке с GitHub.");
    }
}
