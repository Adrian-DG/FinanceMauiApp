using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using FinanceApp.Models;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

/// <summary>Cuenta para mostrar en un Picker ("Ahorro Popular · RD$").</summary>
public class AccountChoice
{
    public AccountChoice(SavingsAccount? account, string? noneText = null)
    {
        Account = account;
        Display = account is null ? noneText ?? "(Ninguna)" : $"{account.Name} · {Money.Symbol(account.Currency)}";
    }

    public SavingsAccount? Account { get; }
    public int Id => Account?.Id ?? 0;
    public Currency Currency => Account?.Currency ?? Currency.DOP;
    public string Display { get; }
    public override string ToString() => Display;

    public static async Task<List<AccountChoice>> LoadAsync(Database db, string? noneText = null)
    {
        var list = (await db.GetAllAsync<SavingsAccount>())
            .OrderBy(a => a.Type).ThenBy(a => a.Name)
            .Select(a => new AccountChoice(a)).ToList();
        if (noneText is not null)
            list.Insert(0, new AccountChoice(null, noneText));
        return list;
    }
}

/// <summary>Selector de categoría + subcategoría reutilizable en formularios.</summary>
public partial class CategorySelector : ObservableObject
{
    private static readonly Category NoCategory = new() { Id = 0, Name = "(Sin categoría)" };
    private static readonly Category NoSub = new() { Id = 0, Name = "(Ninguna)" };

    private List<Category> _all = [];
    private CategoryKind _kind;
    private bool _suppress;

    public ObservableCollection<Category> Parents { get; } = [];
    public ObservableCollection<Category> Children { get; } = [];

    [ObservableProperty] public partial Category? SelectedParent { get; set; }
    [ObservableProperty] public partial Category? SelectedChild { get; set; }
    [ObservableProperty] public partial bool HasChildren { get; set; }

    public int SelectedId => SelectedChild is { Id: > 0 } c ? c.Id : SelectedParent?.Id ?? 0;

    public async Task LoadAsync(Database db, CategoryKind kind, int selectedId)
    {
        _all = await db.GetAllAsync<Category>();
        SetKind(kind, selectedId);
    }

    public void SetKind(CategoryKind kind, int? selectedId = null)
    {
        var keep = selectedId ?? SelectedId;
        if (selectedId is null && _kind == kind && Parents.Count > 0) return;
        _kind = kind;

        _suppress = true;
        Parents.Clear();
        Parents.Add(NoCategory);
        foreach (var p in _all.Where(c => c.ParentId == 0 && c.Kind == kind).OrderBy(c => c.Name))
            Parents.Add(p);
        _suppress = false;

        var selected = _all.FirstOrDefault(c => c.Id == keep && c.Kind == kind);
        var parent = selected is null ? null : selected.ParentId == 0 ? selected : _all.FirstOrDefault(c => c.Id == selected.ParentId);
        SelectedParent = Parents.FirstOrDefault(p => p.Id == parent?.Id) ?? NoCategory;
        FillChildren();
        if (selected is { ParentId: > 0 })
            SelectedChild = Children.FirstOrDefault(c => c.Id == selected.Id) ?? NoSub;
    }

    partial void OnSelectedParentChanged(Category? value)
    {
        if (!_suppress) FillChildren();
    }

    private void FillChildren()
    {
        Children.Clear();
        Children.Add(NoSub);
        var parentId = SelectedParent?.Id ?? 0;
        if (parentId != 0)
            foreach (var c in _all.Where(c => c.ParentId == parentId).OrderBy(c => c.Name))
                Children.Add(c);
        HasChildren = Children.Count > 1;
        SelectedChild = NoSub;
    }
}

/// <summary>Opción tipo "chip" seleccionable.</summary>
public partial class ChipOption(int value, string name) : ObservableObject
{
    public int Value { get; } = value;
    public string Name { get; } = name;

    [ObservableProperty] public partial bool IsSelected { get; set; }
}
