using System.Security.Cryptography;

namespace GTAOptimazer.Services;

// --feature-test UpdateFileChecks. Все файлы имитируют EXE и никогда не запускаются.
internal static class UpdateFileChecks
{
    private sealed class ProgressSink(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    public static string SelfTest()
    {
        var lines = new List<string>();
        void Check(string title, bool ok) => lines.Add((ok ? "OK    " : "FAIL  ") + title);
        static bool Throws<T>(Action action) where T : Exception
        {
            try { action(); return false; }
            catch (T) { return true; }
        }

        var temp = Directory.CreateTempSubdirectory("GTATweaker-Update-");
        try
        {
            string dir = temp.FullName;
            string exe = Path.Combine(dir, "Мой GTATweaker-1.0.0.exe");
            string state = temp.CreateSubdirectory("state").FullName;
            byte[] original = "Первая версия"u8.ToArray();
            File.WriteAllBytes(exe, original);
            byte[] payload = new byte[300_001]; // Несколько порций и неполная последняя.
            new Random(42).NextBytes(payload);
            var update = new UpdateInfo("2.0.0", "", "", Convert.ToHexStringLower(SHA256.HashData(payload)), payload.Length);

            UpdateFile Save(UpdateInfo info, IProgress<int> progress = null, CancellationToken token = default)
            {
                using var input = new MemoryStream(payload, writable: false);
                return UpdateFile.SaveAsync(input, dir, info, progress, token).GetAwaiter().GetResult();
            }
            string Part() => Directory.GetFiles(dir, "*.part").Single();
            bool OnlyOriginal() => Directory.GetFiles(dir).Length == 1 && File.ReadAllBytes(exe).SequenceEqual(original)
                && Directory.GetFiles(state).Length == 0;
            bool Rejected(UpdateInfo info) => Throws<InvalidDataException>(() => Save(info).Dispose()) && OnlyOriginal();
            void Finish(string version) => UpdateFile.FinishAsync(exe, state, version).GetAwaiter().GetResult();

            Check("Неверная сумма SHA-256 отклонена, временный файл удалён", Rejected(update with { Sha256 = new string('0', 64) }));
            Check("Неполная загрузка удалена", Rejected(update with { Size = payload.Length + 1 }));
            Check("Загрузка сверх заданного размера остановлена и удалена", Rejected(update with { Size = payload.Length - 1 }));
            using (var cancel = new CancellationTokenSource())
            {
                int last = 0;
                var stop = new ProgressSink(value => { last = value; cancel.Cancel(); });
                bool cancelled = Throws<OperationCanceledException>(() => Save(update, stop, cancel.Token).Dispose());
                Check("Отмена после первой порции удаляет недокачанный файл", cancelled && last is > 0 and < 100 && OnlyOriginal());
            }

            using (var file = Save(update))
            {
                var changed = payload.ToArray();
                changed[^1] ^= 1;
                File.WriteAllBytes(Part(), changed);
                Check("Повторная проверка перед заменой отклоняет изменение одного байта",
                    Throws<InvalidDataException>(() => file.Replace(exe, state).Dispose()));
            }
            Check("После отклонения подмены остался только исходный EXE", OnlyOriginal());

            using (var file = Save(update))
            using (File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.Read))
                Check("Блокировка исходного EXE препятствует замене", Throws<IOException>(() => file.Replace(exe, state).Dispose()));
            Check("После блокировки исходный EXE цел, загрузка удалена", OnlyOriginal());

            // Проверить новый файл можно, переместить его на место старого нельзя.
            using (var file = Save(update))
            using (File.Open(Part(), FileMode.Open, FileAccess.Read, FileShare.Read))
                Check("Ошибка перемещения новой версии прерывает замену", Throws<IOException>(() => file.Replace(exe, state).Dispose()));
            Check("Если замена сорвалась после переименования EXE, прежняя версия восстановлена", OnlyOriginal());

            using (var file = Save(update))
                Check("Недоступная папка для отметки прерывает установку",
                    Throws<DirectoryNotFoundException>(() => file.Replace(exe, Path.Combine(dir, "missing")).Dispose()));
            Check("При ошибке после проверки нового EXE исходный файл возвращается на место", OnlyOriginal());

            var progress = new List<int>();
            using (var file = Save(update, new ProgressSink(progress.Add)))
            {
                Check("Прогресс увеличивается до 100%", progress.Count > 1 && progress[^1] == 100
                    && progress.SequenceEqual(progress.Distinct().Order()));
                Check("До подтверждения исходный EXE не изменился", File.ReadAllBytes(exe).SequenceEqual(original));
                using var installed = file.Replace(exe, state);
                Check("Проверенный EXE защищён от записи до перезапуска",
                    Throws<IOException>(() => File.Open(exe, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose()));
            }
            Check("Новая версия сохранила имя и путь, второго EXE и .bak нет", File.ReadAllBytes(exe).SequenceEqual(payload)
                && Directory.GetFiles(dir, "*.exe").Length == 1 && Directory.GetFiles(dir, "*.bak").Length == 0
                && Directory.GetFiles(dir, "*.part").Length == 0);
            string rollback = Directory.GetFiles(dir, "*.rollback.tmp").Single();
            Finish("1.0.0");
            Check("До запуска нужной версии исходный файл доступен для отката", File.ReadAllBytes(rollback).SequenceEqual(original));

            string marker = Directory.GetFiles(state, "*.pending").Single();
            byte[] hashes = File.ReadAllBytes(marker);
            File.WriteAllBytes(marker, hashes[..^1]);
            Check("Неполная отметка обновления не разрешает удаление",
                Throws<InvalidDataException>(() => Finish(update.Version)) && File.Exists(rollback));
            File.WriteAllBytes(marker, hashes);
            File.WriteAllBytes(rollback, payload);
            Check("Подменённый временный файл не удаляется",
                Throws<InvalidDataException>(() => Finish(update.Version)) && File.Exists(rollback));
            File.WriteAllBytes(rollback, original);
            File.WriteAllBytes(exe, original);
            Check("При подмене нового EXE предыдущая версия остаётся",
                Throws<InvalidDataException>(() => Finish(update.Version)) && File.Exists(rollback));
            File.WriteAllBytes(exe, payload);

            string other = exe + ".1.0.0.12345678.bak";
            File.WriteAllBytes(other, original);
            Task cleanup;
            using (File.Open(rollback, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                cleanup = UpdateFile.FinishAsync(exe, state, update.Version);
                Check("Занятый файл остаётся доступен до выхода старого процесса", !cleanup.IsCompleted && File.Exists(rollback));
            }
            cleanup.GetAwaiter().GetResult();
            Finish(update.Version);
            Check("После снятия блокировки остались только обновлённый EXE и чужой файл",
                Directory.GetFiles(dir).Length == 2 && File.ReadAllBytes(exe).SequenceEqual(payload)
                && File.ReadAllBytes(other).SequenceEqual(original) && Directory.GetFiles(state).Length == 0);
        }
        finally { temp.Delete(recursive: true); }
        return string.Join(Environment.NewLine, lines);
    }
}
