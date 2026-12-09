using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Services;

namespace FinanceApp.ViewModels;

internal static class HealthColors
{
    public static Color For(HealthLevel level) => Resource(level switch
    {
        HealthLevel.Good => "Positive",
        HealthLevel.Warning => "Warning",
        _ => "Negative"
    });

    private static Color Resource(string key) =>
        Application.Current?.Resources.TryGetValue(key, out var v) == true && v is Color c ? c : Colors.Gray;
}

public class InsightView(HealthInsight insight)
{
    public string Icon => insight.Level switch { HealthLevel.Good => "✅", HealthLevel.Warning => "⚠️", _ => "🔴" };
    public string Title => insight.Title;
    public string Text => insight.Text;
    public Color Color => HealthColors.For(insight.Level);
}

public class PillarView(HealthPillar pillar)
{
    public string Icon => pillar.Icon;
    public string Title => pillar.Title;
    public string Headline => pillar.Headline;
    public string ScoreText => pillar.Score is { } s ? $"{s}/100" : "—";
    public Color ScoreColor => pillar.Score is null ? Colors.Gray : HealthColors.For(pillar.Level);
    public double Progress => (pillar.Score ?? 0) / 100.0;
    public string Facts => string.Join("\n", pillar.Facts.Select(f => "• " + f));
    public bool HasFacts => pillar.Facts.Count > 0;
    public IReadOnlyList<InsightView> Insights { get; } = pillar.Insights.Select(i => new InsightView(i)).ToList();
}

public partial class HealthViewModel(FinancialHealthService health) : BaseViewModel
{
    public ObservableCollection<PillarView> Pillars { get; } = [];
    public ObservableCollection<InsightView> Priorities { get; } = [];
    public ObservableCollection<InsightView> Future { get; } = [];

    [ObservableProperty] public partial string ScoreText { get; set; } = "—";
    [ObservableProperty] public partial string Label { get; set; } = string.Empty;
    [ObservableProperty] public partial Color ScoreColor { get; set; } = Colors.Gray;
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty] public partial string Summary { get; set; } = string.Empty;
    [ObservableProperty] public partial string FutureFacts { get; set; } = string.Empty;
    [ObservableProperty] public partial bool HasPriorities { get; set; }

    public override async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            Title = "Salud financiera";
            var r = await health.BuildAsync();
            ScoreText = r.HasEnoughData ? r.Score.ToString() : "—";
            Label = r.Label;
            ScoreColor = r.HasEnoughData ? HealthColors.For(HealthCalculator.LevelOf(r.Score)) : Colors.Gray;
            Progress = r.HasEnoughData ? r.Score / 100.0 : 0;
            Summary = r.HasEnoughData
                ? "Puntaje de 0 a 100 que combina sus gastos vs ingresos, el uso y pago de sus tarjetas, su fondo de emergencia y sus inversiones."
                : "Registre sus ingresos y gastos (o úselos durante un mes) para calcular su puntaje.";

            Pillars.Clear();
            foreach (var p in r.Pillars) Pillars.Add(new PillarView(p));

            // Lo más urgente primero: alertas y advertencias de todos los pilares.
            Priorities.Clear();
            foreach (var i in r.Pillars.SelectMany(p => p.Insights).Concat(r.Future)
                         .Where(i => i.Level != HealthLevel.Good)
                         .OrderBy(i => i.Level).Take(3))
                Priorities.Add(new InsightView(i));
            HasPriorities = Priorities.Count > 0;

            FutureFacts = string.Join("\n", r.FutureFacts.Select(f => "• " + f));
            Future.Clear();
            foreach (var i in r.Future) Future.Add(new InsightView(i));
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            await AlertAsync(ex.Message, "Error");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task Refresh() => LoadAsync();
}
