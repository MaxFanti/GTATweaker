using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace GTAOptimazer.Services;

/// <summary>Загрузка рядом с EXE и замена по явному подтверждению, без запуска скриптов или внешнего установщика.</summary>
internal sealed class UpdateFile : IDisposable
{
    private readonly UpdateInfo release;
    private readonly string path;
    private bool installed;

    private UpdateFile(UpdateInfo release, string path) => (this.release, this.path) = (release, path);

    public static async Task<UpdateFile> DownloadAsync(UpdateInfo update, IProgress<int> progress, CancellationToken token)
    {
        string exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || exe.StartsWith(@"\\") || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || FileVersionInfo.GetVersionInfo(exe).ProductName != "GTATweaker")
            throw new InvalidOperationException("Для обновления запустите автономный EXE с локального диска.");

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(15));
        var ct = limit.Token;
        await AppUpdates.VerifyUpdateSignatureAsync(update, ct).ConfigureAwait(false);
        using var response = await AppUpdates.OpenAssetAsync(update.DownloadUrl, ct).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long length && length != update.Size)
            throw new InvalidDataException("Размер файла не совпал с указанным в выпуске.");
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var file = await SaveAsync(input, Path.GetDirectoryName(exe), update, progress, ct).ConfigureAwait(false);
        try
        {
            var info = FileVersionInfo.GetVersionInfo(file.path);
            if (info.ProductName != "GTATweaker" || info.ProductVersion != update.Version)
                throw new InvalidDataException("Название или версия загруженной программы не совпали с выпуском.");
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    internal static async Task<UpdateFile> SaveAsync(Stream input, string folder, UpdateInfo update,
        IProgress<int> progress, CancellationToken ct)
    {
        string path = Path.Combine(folder, ".GTATweaker-" + Guid.NewGuid().ToString("N") + ".part");
        var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
        var file = new UpdateFile(update, path);
        try
        {
            await using (output)
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                byte[] buffer = new byte[131072];
                long total = 0;
                int percent = -1;
                while (true)
                {
                    int read = await input.ReadAsync(buffer, ct).ConfigureAwait(false);
                    if (read == 0) break;
                    total += read;
                    if (total > update.Size) throw new InvalidDataException("Загружено больше данных, чем указано в выпуске.");
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    int next = (int)(total * 100 / update.Size);
                    if (next != percent) progress?.Report(percent = next);
                }
                if (total != update.Size || Convert.ToHexStringLower(hash.GetHashAndReset()) != update.Sha256)
                    throw new InvalidDataException("Файл загружен не полностью или не совпала сумма SHA-256.");
                output.Flush(true);
            }
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    private FileStream OpenVerified(string file)
    {
        if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Вместо файла обновления обнаружена ссылка.");
        var handle = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (handle.Length != release.Size || Convert.ToHexStringLower(SHA256.HashData(handle)) != release.Sha256)
                throw new InvalidDataException("Файл обновления изменился. Загрузите его ещё раз.");
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }

    // Windows разрешает переименовать работающий EXE на том же диске. Существующие файлы не перезаписываем.
    // Держим проверенную новую версию без доступа на запись до перезапуска, в том числе в переносном режиме.
    public FileStream Install() => Replace(Environment.ProcessPath, UpdateFolder());

    internal FileStream Replace(string exe, string stateFolder)
    {
        using (OpenVerified(path)) { }
        if (File.GetAttributes(exe).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Откройте оригинальный файл программы вместо ссылки.");
        // Пока прежний процесс работает, Windows может не дать удалить его файл.
        // Сохраняем обе суммы для нового процесса, в том числе при запуске через Проводник и UAC.
        byte[] hashes = [.. Convert.FromHexString(release.Sha256), .. HashFile(exe)];
        string backup = RollbackPath(exe, hashes);
        string marker = MarkerPath(stateFolder, exe, release.Version);
        File.Move(exe, backup);
        try
        {
            File.Move(path, exe);
            installed = true;
            var verified = OpenVerified(exe);
            try { WriteMarker(marker, hashes); return verified; }
            catch { verified.Dispose(); throw; }
        }
        catch
        {
            try
            {
                if (installed) { File.Move(exe, path); installed = false; }
                File.Move(backup, exe);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Не удалось восстановить EXE. Предыдущая версия сохранена в файле " + backup, ex);
            }
            throw;
        }
    }

    private static string UpdateFolder() => SecureStore.FellBack
        ? throw new InvalidOperationException("Не удалось открыть защищённую папку для обновления.")
        : SecureStore.Folder;

    private static string MarkerPath(string folder, string exe, string version)
    {
        string key = Path.GetFullPath(exe).ToUpperInvariant() + "\n" + version;
        return Path.Combine(folder, "update-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".pending");
    }

    private static string RollbackPath(string exe, byte[] hashes) =>
        Path.Combine(Path.GetDirectoryName(exe), ".GTATweaker-" + Convert.ToHexStringLower(SHA256.HashData(hashes)) + ".rollback.tmp");

    private static void WriteMarker(string marker, byte[] hashes)
    {
        var output = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                output.Write(hashes);
                output.Flush(true);
            }
        }
        catch
        {
            try { File.Delete(marker); } catch (Exception ex) { Log.Error("очистка отметки обновления", ex); }
            throw;
        }
    }

    private static byte[] HashFile(string file)
    {
        if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Вместо файла программы обнаружена ссылка.");
        using var input = File.OpenRead(file);
        return SHA256.HashData(input);
    }

    public static async Task FinishAfterStartupAsync()
    {
        try
        {
            string exe = Environment.ProcessPath;
            var info = FileVersionInfo.GetVersionInfo(exe);
            if (info.ProductName == "GTATweaker")
                await FinishAsync(exe, UpdateFolder(), info.ProductVersion).ConfigureAwait(false);
        }
        catch (Exception ex) { Log.Error("очистка после обновления", ex); }
    }

    // Удаляем только файл этой замены. При блокировке оставляем отметку для следующего запуска.
    internal static async Task FinishAsync(string exe, string stateFolder, string version)
    {
        string marker = MarkerPath(stateFolder, exe, version);
        if (!File.Exists(marker)) return;
        const int hashSize = SHA256.HashSizeInBytes;
        if (File.GetAttributes(marker).HasFlag(FileAttributes.ReparsePoint) || new FileInfo(marker).Length != 2 * hashSize)
            throw new InvalidDataException("Не удалось прочитать отметку обновления.");
        byte[] hashes = File.ReadAllBytes(marker);
        if (!HashFile(exe).AsSpan().SequenceEqual(hashes.AsSpan(0, hashSize)))
            throw new InvalidDataException("Установленный файл изменён. Временная копия сохранена.");
        string backup = RollbackPath(exe, hashes);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (!HashFile(backup).AsSpan().SequenceEqual(hashes.AsSpan(hashSize)))
                    throw new InvalidDataException("Временная копия изменена и не будет удалена.");
                File.Delete(backup);
                break;
            }
            catch (FileNotFoundException) { break; }
            catch (Exception ex) when (attempt < 10 && ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(500).ConfigureAwait(false);
            }
        }
        File.Delete(marker);
    }

    public void Dispose()
    {
        if (installed) return;
        try { File.Delete(path); } catch (Exception ex) { Log.Error("очистка загрузки обновления", ex); }
    }
}
