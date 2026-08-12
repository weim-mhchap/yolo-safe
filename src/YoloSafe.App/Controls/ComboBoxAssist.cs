using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace YoloSafe.App.Controls;

/// <summary>Keeps custom ComboBox templates mouse-accessible without changing view models.</summary>
public static class ComboBoxAssist
{
    public static readonly DependencyProperty RouteFieldClicksProperty = DependencyProperty.RegisterAttached(
        "RouteFieldClicks",
        typeof(bool),
        typeof(ComboBoxAssist),
        new PropertyMetadata(false, OnRouteFieldClicksChanged));

    public static bool GetRouteFieldClicks(DependencyObject element) =>
        (bool)element.GetValue(RouteFieldClicksProperty);

    public static void SetRouteFieldClicks(DependencyObject element, bool value) =>
        element.SetValue(RouteFieldClicksProperty, value);

    private static void OnRouteFieldClicksChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs args)
    {
        if (dependencyObject is not UIElement host)
        {
            return;
        }

        if ((bool)args.NewValue)
        {
            host.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(OnHostPreviewMouseLeftButtonDown), true);
        }
        else
        {
            host.RemoveHandler(UIElement.PreviewMouseLeftButtonDownEvent,
                new MouseButtonEventHandler(OnHostPreviewMouseLeftButtonDown));
        }
    }

    private static void OnHostPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs args)
    {
        if (sender is not UIElement host)
        {
            return;
        }

        var point = args.GetPosition(host);
        var comboBox = EnumerateVisualChildren<ComboBox>(host)
            .FirstOrDefault(candidate => candidate.IsVisible && candidate.IsEnabled &&
                new Rect(candidate.TranslatePoint(new Point(), host), candidate.RenderSize).Contains(point));
        if (comboBox is null)
        {
            return;
        }

        comboBox.Focus();
        comboBox.IsDropDownOpen = !comboBox.IsDropDownOpen;
        args.Handled = true;
    }

    private static IEnumerable<T> EnumerateVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in EnumerateVisualChildren<T>(child))
            {
                yield return descendant;
            }
        }
    }
}
