using Microsoft.Maui.Controls.Shapes;

namespace FinanceApp.Services;

/// <summary>
/// Aviso breve en la parte inferior de la pantalla ("Guardado", "Tasa guardada"…) que desaparece solo.
/// Reemplaza los diálogos de confirmación que había que cerrar a mano.
/// </summary>
public static class Toast
{
    private static Border? _current;

    /// <summary>Muestra el mensaje sobre la página visible (tras navegar, la de destino).</summary>
    public static void Show(string message, int milliseconds = 2500) =>
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                // Esperar a que termine la navegación para mostrarlo en la página de destino.
                await Task.Delay(150);
                if (Shell.Current?.CurrentPage is not ContentPage page || page.Content is null) return;
                Remove();

                var toast = new Border
                {
                    Padding = new Thickness(16, 12),
                    Margin = new Thickness(24, 0, 24, 96),
                    StrokeThickness = 0,
                    StrokeShape = new RoundRectangle { CornerRadius = 12 },
                    BackgroundColor = Color.FromArgb("#E60B2545"),
                    HorizontalOptions = LayoutOptions.Center,
                    VerticalOptions = LayoutOptions.End,
                    InputTransparent = true,
                    MaximumWidthRequest = 520,
                    Opacity = 0,
                    Content = new Label { Text = message, TextColor = Colors.White, FontSize = 14, HorizontalTextAlignment = TextAlignment.Center }
                };

                // Se superpone en un Grid; si la página no tiene uno como raíz, se envuelve temporalmente.
                var host = page.Content as Grid;
                View? wrapped = null;
                if (host is null)
                {
                    wrapped = page.Content;
                    host = new Grid();
                    page.Content = host;
                    host.Children.Add(wrapped);
                }
                if (host.RowDefinitions.Count > 1) Grid.SetRowSpan(toast, host.RowDefinitions.Count);
                if (host.ColumnDefinitions.Count > 1) Grid.SetColumnSpan(toast, host.ColumnDefinitions.Count);
                host.Children.Add(toast);
                _current = toast;
                SemanticScreenReader.Announce(message);

                await toast.FadeToAsync(1, 150);
                await Task.Delay(milliseconds);
                await toast.FadeToAsync(0, 250);
                host.Children.Remove(toast);
                if (wrapped is not null && page.Content == host)
                {
                    host.Children.Remove(wrapped);
                    page.Content = wrapped;
                }
                if (_current == toast) _current = null;
            }
            catch (Exception ex)
            {
                CrashLog.Write(ex); // un aviso nunca debe cerrar la app
            }
        });

    private static void Remove()
    {
        if (_current?.Parent is Layout layout) layout.Children.Remove(_current);
        _current = null;
    }
}
