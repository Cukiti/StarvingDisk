using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using StarvingDisk.Services;

namespace StarvingDisk.ViewModels;

public partial class SettingsViewModel
{
    private bool _recoveryWorkspaceBusy;
    [ObservableProperty] private SettingsBackupReview? _backupReview;
    [ObservableProperty] private bool _backupReviewAcknowledged;
    [ObservableProperty] private string _recoveryMessage = string.Empty;
    [ObservableProperty] private string _preservedSettingsPath = string.Empty;
    public bool HasBackupReview => BackupReview is not null;
    public bool RestartRequired => _settingsStore.RecoveryRequiresRestart;
    public bool CanEditSettings => !RestartRequired;

    public void SetRecoveryWorkspaceBusy(bool busy)
    {
        _recoveryWorkspaceBusy = busy;
        ReviewSettingsBackupCommand.NotifyCanExecuteChanged();
        RestoreSettingsBackupCommand.NotifyCanExecuteChanged();
        CloseForSettingsRestartCommand.NotifyCanExecuteChanged();
    }

    partial void OnBackupReviewChanged(SettingsBackupReview? value)
    { OnPropertyChanged(nameof(HasBackupReview)); RestoreSettingsBackupCommand.NotifyCanExecuteChanged(); }
    partial void OnBackupReviewAcknowledgedChanged(bool value) => RestoreSettingsBackupCommand.NotifyCanExecuteChanged();
    private bool CanReviewSettingsBackup() => HasPersistenceIssue && !RestartRequired && !_recoveryWorkspaceBusy;
    private bool CanRestoreSettingsBackup() => BackupReview is not null && BackupReviewAcknowledged && !RestartRequired && !_recoveryWorkspaceBusy;
    private bool CanCloseForSettingsRestart() => RestartRequired && !_recoveryWorkspaceBusy;

    [RelayCommand(CanExecute = nameof(CanReviewSettingsBackup))]
    private void ReviewSettingsBackup()
    {
        if (!CanReviewSettingsBackup()) return;
        DiscardSettingsBackupReview();
        try
        {
            BackupReview = _settingsStore.ReviewBackup();
            RecoveryMessage = "Revisa el respaldo completo y sus protecciones. Todavía no se ha restaurado nada.";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            RecoveryMessage = error is InvalidDataException ? error.Message
                : "No se pudo leer un respaldo válido. Se conservan los archivos; revisa su disponibilidad y formato.";
        }
    }

    [RelayCommand]
    private void DiscardSettingsBackupReview()
    {
        BackupReviewAcknowledged = false;
        BackupReview = null;
        RecoveryMessage = string.Empty;
    }

    [RelayCommand(CanExecute = nameof(CanRestoreSettingsBackup))]
    private void RestoreSettingsBackup()
    {
        if (!CanRestoreSettingsBackup()) return;
        try
        {
            var result = _settingsStore.RestoreReviewedBackup(BackupReview!);
            PreservedSettingsPath = result.PreservedPrimaryPath ?? string.Empty;
            RecoveryMessage = "Respaldo restaurado. Reinicia StarvingDisk para cargarlo y volver a verificar los archivos.";
            PersistenceMessage = "Recuperación aplicada. Esta sesión no guardará ajustes ni autorizará cambios de archivos; cierra y abre StarvingDisk.";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            RecoveryMessage = RestartRequired
                ? "No se pudo completar la sustitución. Se conservan los archivos disponibles; reinicia y vuelve a revisar antes de continuar."
                : "No se restauró el respaldo. Los archivos pueden haber cambiado o estar bloqueados; prepara otra revisión.";
        }
        finally
        {
            BackupReviewAcknowledged = false;
            BackupReview = null;
            OnPropertyChanged(nameof(RestartRequired)); OnPropertyChanged(nameof(CanEditSettings));
            OnPropertyChanged(nameof(ShowPersistenceNotice));
            SetRecoveryWorkspaceBusy(_recoveryWorkspaceBusy);
            WeakReferenceMessenger.Default.Send(new StatusMessage(RecoveryMessage));
        }
    }

    [RelayCommand(CanExecute = nameof(CanCloseForSettingsRestart))]
    private void CloseForSettingsRestart()
    { if (CanCloseForSettingsRestart()) _closeForRestart(); }
}
