namespace FinanceApp.Services;

/// <summary>Un respaldo guardado fuera de la app (sobrevive a desinstalar).</summary>
public record BackupInfo(string Name, DateTime Date, string Location);

/// <summary>
/// Respaldos de la base de datos en una carpeta que no se borra al desinstalar
/// (Android: Descargas/MisFinanzas; Windows: Documentos\MisFinanzas\Respaldos), compartir y restaurar.
/// </summary>
public class BackupService(Database db)
{
    private const string KeyAuto = "Backup.Auto";
    private const string KeyLast = "Backup.Last";
    private const string KeyRestoreOffered = "Backup.RestoreOffered";
    private const string AutoPrefix = "MisFinanzas-auto-";
    private const int KeepAuto = 7;

    public static bool AutoEnabled
    {
        get => Preferences.Default.Get(KeyAuto, true);
        set => Preferences.Default.Set(KeyAuto, value);
    }

    public static DateTime? LastBackup
    {
        get => Preferences.Default.Get(KeyLast, string.Empty) is { Length: > 0 } s && DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : null;
        private set => Preferences.Default.Set(KeyLast, value?.ToString("s", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
    }

    /// <summary>Si la plataforma permite guardar respaldos en una carpeta pública.</summary>
    public static bool CanSaveToFolder =>
#if ANDROID
        OperatingSystem.IsAndroidVersionAtLeast(29);
#elif WINDOWS
        true;
#else
        false;
#endif

    public static string FolderDescription =>
#if ANDROID
        "Descargas › MisFinanzas";
#elif WINDOWS
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MisFinanzas", "Respaldos");
#else
        "";
#endif

    /// <summary>Copia la base de datos a un archivo temporal con el nombre indicado.</summary>
    private async Task<string> SnapshotAsync(string name)
    {
        var path = Path.Combine(FileSystem.CacheDirectory, name);
        await db.BackupToAsync(path);
        return path;
    }

    private static string ManualName() => $"MisFinanzas-respaldo-{DateTime.Now:yyyyMMdd-HHmm}.db3";

    /// <summary>Guarda un respaldo en la carpeta pública. Devuelve dónde quedó.</summary>
    public async Task<string> SaveToFolderAsync(bool automatic = false)
    {
        var name = automatic ? $"{AutoPrefix}{DateTime.Now:yyyyMMdd}.db3" : ManualName();
        var temp = await SnapshotAsync(name);
        try
        {
            var where = await PublicFolder.SaveAsync(temp, name, automatic ? AutoPrefix : null, KeepAuto);
            LastBackup = DateTime.Now;
            return where;
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>Abre el diálogo de compartir (Drive, correo, WhatsApp…) con un respaldo.</summary>
    public async Task ShareAsync()
    {
        var temp = await SnapshotAsync(ManualName());
        await Share.Default.RequestAsync(new ShareFileRequest
        {
            Title = "Respaldo de Mis Finanzas",
            File = new ShareFile(temp, "application/octet-stream")
        });
        LastBackup = DateTime.Now;
    }

    /// <summary>Respaldo automático diario (al abrir la app), si hay datos y está activado.</summary>
    public async Task AutoBackupIfDueAsync()
    {
        try
        {
            if (!AutoEnabled || !CanSaveToFolder) return;
            if (LastBackup?.Date == DateTime.Today) return;
            if (await db.IsEmptyAsync()) return;
            await SaveToFolderAsync(automatic: true);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
        }
    }

    /// <summary>Respaldos guardados en la carpeta pública (más recientes primero).</summary>
    public Task<List<BackupInfo>> ListAsync() => PublicFolder.ListAsync();

    /// <summary>Restaura desde un archivo elegido por el usuario (se copia primero a la caché).</summary>
    public async Task RestoreAsync(FileResult file)
    {
        var temp = Path.Combine(FileSystem.CacheDirectory, "restaurar.db3");
        TryDelete(temp);
        await using (var input = await file.OpenReadAsync())
        await using (var output = File.Create(temp))
            await input.CopyToAsync(output);
        try
        {
            await db.RestoreFromAsync(temp);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>Restaura uno de los respaldos de la carpeta pública.</summary>
    public async Task RestoreAsync(BackupInfo backup)
    {
        var temp = Path.Combine(FileSystem.CacheDirectory, "restaurar.db3");
        TryDelete(temp);
        await PublicFolder.CopyToAsync(backup, temp);
        try
        {
            await db.RestoreFromAsync(temp);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>Elimina uno de los respaldos de la carpeta pública.</summary>
    public Task DeleteAsync(BackupInfo backup) => PublicFolder.DeleteAsync(backup);

    /// <summary>Una vez por instalación: si la app está vacía, ofrecer restaurar un respaldo.</summary>
    public async Task<bool> ShouldOfferRestoreAsync()
    {
        if (Preferences.Default.Get(KeyRestoreOffered, false)) return false;
        Preferences.Default.Set(KeyRestoreOffered, true);
        return await db.IsEmptyAsync();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}

/// <summary>Carpeta pública de respaldos según la plataforma.</summary>
internal static class PublicFolder
{
#if WINDOWS
    private static string Dir => Directory.CreateDirectory(BackupService.FolderDescription).FullName;

    public static Task<string> SaveAsync(string source, string name, string? prunePrefix, int keep)
    {
        var target = Path.Combine(Dir, name);
        File.Copy(source, target, overwrite: true);
        if (prunePrefix is not null)
            foreach (var old in Directory.GetFiles(Dir, prunePrefix + "*.db3").OrderByDescending(f => f).Skip(keep))
                File.Delete(old);
        return Task.FromResult(target);
    }

    public static Task<List<BackupInfo>> ListAsync() => Task.FromResult(
        Directory.GetFiles(Dir, "MisFinanzas-*.db3")
            .Select(f => new BackupInfo(Path.GetFileName(f), File.GetLastWriteTime(f), f))
            .OrderByDescending(b => b.Date).ToList());

    public static Task CopyToAsync(BackupInfo backup, string target)
    {
        File.Copy(backup.Location, target, overwrite: true);
        return Task.CompletedTask;
    }

    public static Task DeleteAsync(BackupInfo backup)
    {
        // Solo archivos dentro de la carpeta de respaldos.
        var full = Path.GetFullPath(backup.Location);
        if (!string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(Dir), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("El archivo no está en la carpeta de respaldos.");
        if (File.Exists(full)) File.Delete(full);
        return Task.CompletedTask;
    }
#elif ANDROID
    private static string RelativePath => Android.OS.Environment.DirectoryDownloads + "/MisFinanzas/";

    public static async Task<string> SaveAsync(string source, string name, string? prunePrefix, int keep)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(29)) throw new PlatformNotSupportedException();
        var resolver = Platform.AppContext.ContentResolver!;
        var collection = Android.Provider.MediaStore.Downloads.ExternalContentUri!;

        // El de hoy (automático) se reemplaza si ya existe.
        foreach (var existing in (await ListAsync()).Where(b => b.Name == name))
            resolver.Delete(Android.Net.Uri.Parse(existing.Location)!, null, null);

        var values = new Android.Content.ContentValues();
        values.Put(Android.Provider.MediaStore.IMediaColumns.DisplayName, name);
        values.Put(Android.Provider.MediaStore.IMediaColumns.MimeType, "application/octet-stream");
        values.Put(Android.Provider.MediaStore.IMediaColumns.RelativePath, RelativePath);
        values.Put(Android.Provider.MediaStore.IMediaColumns.IsPending, 1);
        var uri = resolver.Insert(collection, values) ?? throw new IOException("No se pudo crear el archivo en Descargas.");
        await using (var output = resolver.OpenOutputStream(uri) ?? throw new IOException("No se pudo escribir en Descargas."))
        await using (var input = File.OpenRead(source))
            await input.CopyToAsync(output);
        values.Clear();
        values.Put(Android.Provider.MediaStore.IMediaColumns.IsPending, 0);
        resolver.Update(uri, values, null, null);

        if (prunePrefix is not null)
            foreach (var old in (await ListAsync()).Where(b => b.Name.StartsWith(prunePrefix)).Skip(keep))
                resolver.Delete(Android.Net.Uri.Parse(old.Location)!, null, null);
        return "Descargas/MisFinanzas/" + name;
    }

    /// <summary>Solo lista los respaldos creados por esta instalación (Android no deja ver los demás sin el selector).</summary>
    public static Task<List<BackupInfo>> ListAsync()
    {
        var list = new List<BackupInfo>();
        if (!OperatingSystem.IsAndroidVersionAtLeast(29)) return Task.FromResult(list);
        var resolver = Platform.AppContext.ContentResolver!;
        var collection = Android.Provider.MediaStore.Downloads.ExternalContentUri!;
        string[] projection = [Android.Provider.IBaseColumns.Id, Android.Provider.MediaStore.IMediaColumns.DisplayName, Android.Provider.MediaStore.IMediaColumns.DateModified];
        using var cursor = resolver.Query(collection, projection,
            $"{Android.Provider.MediaStore.IMediaColumns.RelativePath} = ? AND {Android.Provider.MediaStore.IMediaColumns.DisplayName} LIKE ?",
            [RelativePath, "MisFinanzas-%"], $"{Android.Provider.MediaStore.IMediaColumns.DateModified} DESC");
        while (cursor?.MoveToNext() == true)
        {
            var id = cursor.GetLong(0);
            var uri = Android.Content.ContentUris.WithAppendedId(collection, id);
            list.Add(new BackupInfo(cursor.GetString(1) ?? "", DateTimeOffset.FromUnixTimeSeconds(cursor.GetLong(2)).LocalDateTime, uri.ToString()!));
        }
        return Task.FromResult(list);
    }

    public static async Task CopyToAsync(BackupInfo backup, string target)
    {
        var resolver = Platform.AppContext.ContentResolver!;
        await using var input = resolver.OpenInputStream(Android.Net.Uri.Parse(backup.Location)!) ?? throw new IOException("No se pudo abrir el respaldo.");
        await using var output = File.Create(target);
        await input.CopyToAsync(output);
    }

    public static Task DeleteAsync(BackupInfo backup)
    {
        var resolver = Platform.AppContext.ContentResolver!;
        if (resolver.Delete(Android.Net.Uri.Parse(backup.Location)!, null, null) == 0)
            throw new IOException("No se pudo eliminar el respaldo.");
        return Task.CompletedTask;
    }
#else
    public static Task<string> SaveAsync(string source, string name, string? prunePrefix, int keep) => throw new PlatformNotSupportedException();
    public static Task<List<BackupInfo>> ListAsync() => Task.FromResult(new List<BackupInfo>());
    public static Task CopyToAsync(BackupInfo backup, string target) => throw new PlatformNotSupportedException();
    public static Task DeleteAsync(BackupInfo backup) => throw new PlatformNotSupportedException();
#endif
}
