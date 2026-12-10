using System.ComponentModel;
using FinanceApp.ViewModels;

namespace FinanceApp.Views;

/// <summary>
/// Validación en línea: <c>views:FieldError.Name="Amount"</c> en un Entry/Picker/DatePicker indica qué propiedad
/// del formulario edita. Si al guardar esa propiedad tiene el error, el campo se resalta, se muestra el mensaje
/// justo debajo, se desplaza la pantalla hasta él y recibe el foco.
/// </summary>
public static class FieldError
{
    public static readonly BindableProperty NameProperty =
        BindableProperty.CreateAttached("Name", typeof(string), typeof(FieldError), null, propertyChanged: OnNameChanged);

    private static readonly BindableProperty StateProperty =
        BindableProperty.CreateAttached("State", typeof(State), typeof(FieldError), null);

    public static string? GetName(BindableObject view) => (string?)view.GetValue(NameProperty);
    public static void SetName(BindableObject view, string? value) => view.SetValue(NameProperty, value);

    private static readonly Color ErrorTint = Color.FromArgb("#1FB91C1C");

    /// <summary>Estado por campo: el formulario observado, la etiqueta del mensaje y el fondo original.</summary>
    private sealed class State
    {
        public EditViewModelBase? Form;
        public Label? Message;
        public Color? OriginalBackground;
        public PropertyChangedEventHandler? Handler;
    }

    private static void OnNameChanged(BindableObject bindable, object? oldValue, object? newValue)
    {
        if (bindable is not View view) return;
        view.BindingContextChanged -= OnContextChanged;
        view.BindingContextChanged += OnContextChanged;
        Attach(view);
    }

    private static void OnContextChanged(object? sender, EventArgs e)
    {
        if (sender is View view) Attach(view);
    }

    private static void Attach(View view)
    {
        var state = (State?)view.GetValue(StateProperty) ?? new State();
        view.SetValue(StateProperty, state);
        if (state.Form is not null && state.Handler is not null)
            state.Form.PropertyChanged -= state.Handler;

        state.Form = view.BindingContext as EditViewModelBase;
        if (state.Form is null || GetName(view) is not { } name) return;
        state.Form.RegisterField(name);
        state.Handler = (_, e) =>
        {
            if (e.PropertyName is nameof(EditViewModelBase.ErrorField) or nameof(EditViewModelBase.ValidationMessage))
                MainThread.BeginInvokeOnMainThread(() => Update(view, state, name));
        };
        state.Form.PropertyChanged += state.Handler;
    }

    private static void Update(View view, State state, string name)
    {
        var form = state.Form;
        var hasError = form is not null && form.ErrorField == name && form.ValidationMessage.Length > 0;
        var layout = view.Parent as Layout;

        if (!hasError)
        {
            if (state.Message is not null) layout?.Children.Remove(state.Message);
            state.Message = null;
            if (state.OriginalBackground is not null || view.BackgroundColor == ErrorTint)
                view.BackgroundColor = state.OriginalBackground;
            return;
        }

        state.OriginalBackground ??= view.BackgroundColor;
        view.BackgroundColor = ErrorTint;
        if (state.Message is null && layout is not null)
        {
            state.Message = new Label
            {
                FontSize = 13,
                Margin = new Thickness(2, 2, 0, 4),
                TextColor = Application.Current?.RequestedTheme == AppTheme.Dark ? Color.FromArgb("#F87171") : Color.FromArgb("#B91C1C")
            };
            // Debajo del campo; en un Grid no hay lugar en la celda: el mensaje va en la barra de Guardar.
            if (layout is not Grid)
                layout.Children.Insert(layout.Children.IndexOf(view) + 1, state.Message);
            else
                state.Message = null;
        }
        if (state.Message is not null) state.Message.Text = "⚠ " + form!.ValidationMessage;
        else form!.ShowValidationBanner = true;

        // Llevar el campo a la vista y darle el foco.
        if (FindScrollView(view) is { } scroll)
            _ = scroll.ScrollToAsync(view, ScrollToPosition.Center, true);
        view.Focus();
    }

    private static ScrollView? FindScrollView(Element? e)
    {
        while (e is not null and not ScrollView) e = e.Parent;
        return e as ScrollView;
    }
}
