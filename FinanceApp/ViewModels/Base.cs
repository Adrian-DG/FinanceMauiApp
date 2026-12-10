using FinanceApp.Services;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FinanceApp.ViewModels;

public interface ILoadable
{
    Task LoadAsync();
}

public abstract partial class BaseViewModel : ObservableObject, ILoadable
{
    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public abstract Task LoadAsync();

    protected static Page CurrentPage => Shell.Current.CurrentPage;

    // En Windows solo puede haber un diálogo abierto a la vez (si no, la app se cierra).
    private static readonly SemaphoreSlim DialogLock = new(1, 1);

    protected static async Task AlertAsync(string message, string title = "Aviso")
    {
        await DialogLock.WaitAsync();
        try { await CurrentPage.DisplayAlertAsync(title, message, "Aceptar"); }
        finally { DialogLock.Release(); }
    }

    protected static async Task<bool> ConfirmAsync(string message, string title = "Confirmar", string accept = "Sí", string cancel = "No")
    {
        await DialogLock.WaitAsync();
        try { return await CurrentPage.DisplayAlertAsync(title, message, accept, cancel); }
        finally { DialogLock.Release(); }
    }

    /// <summary>
    /// Muestra un error al usuario: el mensaje de un <see cref="UserMessageException"/> tal cual;
    /// cualquier otro, con un texto genérico (el detalle técnico se guarda en el registro de errores).
    /// </summary>
    protected static Task ErrorAsync(Exception ex, string title = "No se pudo completar")
    {
        if (ex is not UserMessageException) CrashLog.Write(ex);
        return AlertAsync(Texts.ForUser(ex), title);
    }

    protected static async Task<string?> ChooseAsync(string title, params string[] options)
    {
        await DialogLock.WaitAsync();
        try { return await CurrentPage.DisplayActionSheetAsync(title, "Cancelar", null, options); }
        finally { DialogLock.Release(); }
    }

    protected static async Task<string?> PromptAsync(string title, string message, string initialValue = "")
    {
        await DialogLock.WaitAsync();
        try { return await CurrentPage.DisplayPromptAsync(title, message, "Aceptar", "Cancelar", initialValue: initialValue); }
        finally { DialogLock.Release(); }
    }

    protected static Task GoBackAsync() => Shell.Current.GoToAsync("..");

    protected static Task GoToAsync(string route) => Shell.Current.GoToAsync(route);

    protected static Task GoToAsync(string route, IDictionary<string, object> parameters) =>
        Shell.Current.GoToAsync(route, parameters);
}

/// <summary>Tono visual de un monto.</summary>
public enum Tone { Neutral, Positive, Negative }

/// <summary>Fila genérica para mostrar en las listas.</summary>
public class ListRow
{
    public int Id { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string Right { get; init; } = string.Empty;
    public string RightDetail { get; init; } = string.Empty;
    public string Badge { get; init; } = string.Empty;
    public Tone Tone { get; init; }
    public bool IsChild { get; init; }
    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);
    public bool HasRightDetail => !string.IsNullOrEmpty(RightDetail);
    public bool HasBadge => !string.IsNullOrEmpty(Badge);
    public bool IsPositive => Tone == Tone.Positive;
    public bool IsNegative => Tone == Tone.Negative;
    public Thickness Indent => IsChild ? new Thickness(24, 0, 0, 0) : new Thickness(0);
}

/// <summary>Base para las páginas de lista (bancos, cuentas, tarjetas, préstamos, ingresos, gastos).</summary>
public abstract partial class ListViewModelBase : BaseViewModel
{
    public ObservableCollection<ListRow> Items { get; } = [];

    [ObservableProperty]
    public partial string Summary { get; set; } = string.Empty;

    public bool HasSummary => !string.IsNullOrEmpty(Summary);

    partial void OnSummaryChanged(string value) => OnPropertyChanged(nameof(HasSummary));

    public abstract string EmptyText { get; }
    public abstract string AddText { get; }

    /// <summary>Ruta a la que navegar al abrir un elemento (recibe ?id=).</summary>
    protected abstract string OpenRoute { get; }
    /// <summary>Ruta de creación.</summary>
    protected abstract string NewRoute { get; }

    protected abstract Task<IEnumerable<ListRow>> GetRowsAsync();

    private bool _loading;

    [RelayCommand]
    private Task Refresh() => LoadAsync();

    public override async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        IsBusy = true;
        try
        {
            var rows = await GetRowsAsync();
            Items.Clear();
            foreach (var r in rows)
                Items.Add(r);
        }
        catch (Exception ex)
        {
            await ErrorAsync(ex);
        }
        finally
        {
            IsBusy = false;
            _loading = false;
        }
    }

    [RelayCommand]
    private Task Add() => GoToAsync(NewRoute);

    [RelayCommand]
    private Task Open(ListRow? row) => row is null ? Task.CompletedTask : GoToAsync($"{OpenRoute}?id={row.Id}");
}

/// <summary>Base para formularios de creación/edición. Recibe el parámetro "id" por navegación.</summary>
public abstract partial class EditViewModelBase : BaseViewModel, IQueryAttributable
{
    private bool _loaded;

    public int Id { get; protected set; }

    public bool IsExisting => Id != 0;

    public virtual void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        Id = query.TryGetValue("id", out var v) && int.TryParse(v?.ToString(), out var id) ? id : 0;
        _loaded = false;
        OnPropertyChanged(nameof(IsExisting));
    }

    public override async Task LoadAsync()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            await LoadItemAsync();
        }
        catch (Exception ex)
        {
            await ErrorAsync(ex);
        }
    }

    protected abstract Task LoadItemAsync();

    /// <summary>Devuelve un mensaje de error o null si es válido.</summary>
    protected abstract string? Validate();

    protected abstract Task SaveItemAsync();

    protected abstract Task<bool> DeleteItemAsync();

    /// <summary>Qué se elimina, para la confirmación (ej. el banco "Banco Popular").</summary>
    protected virtual string DeleteSubject => "este registro";

    /// <summary>"el banco \"Popular\"", o solo el sustantivo si no tiene nombre.</summary>
    protected static string Named(string noun, string? name) =>
        string.IsNullOrWhiteSpace(name) ? noun : $"{noun} \"{name.Trim()}\"";

    /// <summary>Ruta tras eliminar (por defecto, volver atrás).</summary>
    protected virtual string AfterDeleteRoute => "..";

    [RelayCommand]
    private async Task Save()
    {
        var error = Validate();
        if (error is not null)
        {
            await AlertAsync(error);
            return;
        }
        try
        {
            await SaveItemAsync();
            await GoBackAsync();
        }
        catch (Exception ex)
        {
            await ErrorAsync(ex);
        }
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (!IsExisting) return;
        if (!await ConfirmAsync($"¿Eliminar {DeleteSubject}? Esta acción no se puede deshacer.", "Eliminar", "Eliminar", "Cancelar")) return;
        try
        {
            if (await DeleteItemAsync())
                await GoToAsync(AfterDeleteRoute);
        }
        catch (Exception ex)
        {
            await ErrorAsync(ex);
        }
    }
}
