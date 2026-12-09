using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

public class BackupRow(BackupInfo info)
{
    public BackupInfo Info { get; } = info;
    public string Name => Info.Name;
    public string Detail => Money.Date(Info.Date) + " " + Info.Date.ToString("HH:mm")
        + (Info.Name.Contains("-auto-") ? " · automático" : "");
}

public partial class BackupViewModel(BackupService backups) : BaseViewModel
{
    public ObservableCollection<BackupRow> Backups { get; } = [];

    public bool CanSaveToFolder => BackupService.CanSaveToFolder;
    public string FolderText => CanSaveToFolder
        ? $"Los respaldos se guardan en {BackupService.FolderDescription}: esa carpeta no se borra al desinstalar la app."
        : "En este dispositivo use \"Compartir respaldo\" para guardarlo en la nube o enviárselo por correo.";

    [ObservableProperty] public partial bool AutoBackup { get; set; }
    [ObservableProperty] public partial string LastText { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasBackups { get; set; }

    partial void OnAutoBackupChanged(bool value) => BackupService.AutoEnabled = value;

    public override async Task LoadAsync()
    {
        Title = "Respaldo de datos";
        AutoBackup = BackupService.AutoEnabled;
        LastText = BackupService.LastBackup is { } d
            ? $"Último respaldo: {Money.Date(d)} {d:HH:mm}"
            : "Aún no se ha hecho un respaldo en este dispositivo.";
        Backups.Clear();
        try
        {
            foreach (var b in await backups.ListAsync()) Backups.Add(new BackupRow(b));
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
        HasBackups = Backups.Count > 0;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var where = await backups.SaveToFolderAsync();
            await AlertAsync($"Respaldo guardado en:\n{where}", "Respaldo listo");
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await AlertAsync($"No se pudo guardar el respaldo: {ex.Message}", "Error");
        }
        finally
        {
            IsBusy = false;
        }
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ShareAsync()
    {
        try
        {
            await backups.ShareAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await AlertAsync($"No se pudo compartir el respaldo: {ex.Message}", "Error");
        }
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RestoreFromFileAsync()
    {
        try
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Elija el respaldo de Mis Finanzas (.db3)" });
            if (file is null) return;
            if (!await ConfirmRestoreAsync(file.FileName)) return;
            await backups.RestoreAsync(file);
            await RestoredAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await AlertAsync(ex.Message, "No se pudo restaurar");
        }
    }

    [RelayCommand]
    private async Task RestoreRowAsync(BackupRow? row)
    {
        if (row is null) return;
        try
        {
            if (!await ConfirmRestoreAsync(row.Name)) return;
            await backups.RestoreAsync(row.Info);
            await RestoredAsync();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await AlertAsync(ex.Message, "No se pudo restaurar");
        }
    }

    private Task<bool> ConfirmRestoreAsync(string name) => ConfirmAsync(
        $"Se reemplazarán TODOS los datos actuales por los del respaldo \"{name}\". ¿Continuar?", "Restaurar respaldo");

    private async Task RestoredAsync()
    {
        await AlertAsync("Los datos se restauraron correctamente.", "Listo");
        await GoToAsync("//home");
    }
}
