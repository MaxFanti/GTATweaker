using System.IO;
using System.Windows;
using GTAOptimazer.Services;

namespace GTAOptimazer;

public partial class MainWindow
{
    private const string GraphicsTargetKey = "gta.graphics.target";

    private void BindEditor(Action<bool, GtaProfile> change, GtaTargets files)
    {
        void Connect(Panels.GtaTargetPicker picker, Window owner)
        {
            picker.Bind(files);
            picker.Selected += target =>
            {
                if (target != GraphicsEditor.Target)
                {
                    if (GraphicsEditor.Pending > 0 && !ConfirmDiscard(false, owner))
                    {
                        picker.Update(GraphicsEditor.Target);
                        return;
                    }
                    GraphicsEditor.LoadTarget(target);
                }
                Remember(target, owner);
            };
        }
        void Remember(GtaTarget target, Window owner)
        {
            string previous = settings.Get(GraphicsTargetKey);
            if (previous == target.Id) return;
            settings.Set(GraphicsTargetKey, target.Id);
            if (settings.TrySave()) return;
            settings.Set(GraphicsTargetKey, previous);
            new Panels.GraphicsReview(owner, null, "Не удалось запомнить игру",
                $"Выбрана {target.Title}. Проверьте доступ к папке настроек GTATweaker и выберите игру снова.").ShowDialog();
        }
        GraphicsEditor.ConnectPicker = Connect;
        foreach (var picker in new[] { GamePicker, GraphicsEditor.GamePicker, GraphicsEditor.RecoveryPicker })
            Connect(picker, this);
        QuickProfiles.Selected += index =>
        {
            GraphicsEditor.Choose(index);
            if (index == 4) ShowHome(HomeSection.Graphics);
        };
        GraphicsEditor.Change = change;
        GraphicsEditor.StateChanged += UpdateQuickProfile;
        GraphicsEditor.LoadTarget(files.Initial(settings.Get(GraphicsTargetKey)));
        // Если пользователь принял предложенную игру, начав редактировать профиль,
        // запоминаем её и без повторного нажатия на уже выбранную кнопку.
        void RememberFirstEdit()
        {
            if (GraphicsEditor.Pending == 0) return;
            GraphicsEditor.StateChanged -= RememberFirstEdit;
            Remember(GraphicsEditor.Target, this);
        }
        GraphicsEditor.StateChanged += RememberFirstEdit;
    }

    private void ChangeGta(bool undo, GtaProfile profile)
    {
        var target = GraphicsEditor.Target;
        string path = target.FileName;
        string destination = $"{target.Title}\n{path}";
        try
        {
            if (!undo && !File.Exists(path)) throw new IOException("Файл настроек больше недоступен. Проверьте папку игры или восстановите резервную копию.");
            bool Confirm(string message)
            {
                string note = File.Exists(GtaProfile.Backup(path))
                    ? "Первая резервная копия останется без изменений."
                    : "Перед записью мы сохраним резервную копию.";
                var dialog = undo
                    ? new Panels.GraphicsReview(this, null, "Вернуть исходные настройки?", destination + "\n\n" + message +
                        (GraphicsEditor.Pending > 0 ? "\nТекущий черновик будет сброшен." : ""), "Восстановить")
                    : new Panels.GraphicsReview(this, profile, $"Применить профиль «{GtaProfile.Titles[GraphicsEditor.Selection]}»?",
                        destination + "\n\nЗакройте игру перед применением. " + note +
                        (profile.Resolution != profile.SavedResolution && profile.ScreenWarning is string warning
                            ? "\n" + warning : "") + GraphicsEditor.MemoryWarning, "Применить");
                if (dialog.ShowDialog() != true) return false;
                if (ProcessSnapshot.Get(maxAgeMs: 0).Any(p =>
                    GtaLag.IsGame(p.Name) || p.Name.Equals("GTA5_BE", StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("Перед изменением настроек закройте GTA V, Majestic RP и FiveM.");
                return true;
            }
            bool applied = undo ? GtaProfile.Restore(path, profile, Confirm)
                                : profile.Apply(path, false, Confirm);
            if (!applied) return;
            GraphicsEditor.Refresh(true);
            if (!GraphicsEditor.Ready)
                throw new IOException("Файл записан, но редактор не смог его открыть. " + GraphicsEditor.ProblemMessage);
            new Panels.GraphicsReview(this, null, undo ? "Настройки восстановлены" : "Настройки сохранены",
                destination + "\n\nФайл проверен. Резервная копия сохранена. Запустите " + target.Title + ", чтобы проверить графику в игре.").ShowDialog();
        }
        catch (Exception ex)
        {
            new Panels.GraphicsReview(this, null, "Ошибка при изменении настроек", destination + "\n\n" + ex.Message).ShowDialog();
        }
    }
}
