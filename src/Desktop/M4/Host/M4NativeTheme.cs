using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Harness.Desktop.M4Host;

namespace Harness.Desktop;

/// <summary>Applies validated CSS semantic roles to native windows opened by M4.</summary>
internal static class M4NativeTheme
{
    public const string TextBrushKey = "M4AppearanceText";

    private static M4Appearance _current = M4Appearance.Default;

    public static void Apply(Window window) => Apply(window, _current);

    public static void Apply(Window window, M4Appearance appearance)
    {
        _current = appearance;
        var highContrast = SystemParameters.HighContrast;
        var canvas = Brush(appearance.Canvas);
        var surface = Brush(appearance.Surface);
        var text = Brush(appearance.Text);
        var border = Brush(appearance.Border);
        var accent = Brush(appearance.Accent);
        var resolvedText = highContrast ? SystemColors.WindowTextBrush : text;

        window.Background = highContrast ? SystemColors.WindowBrush : canvas;
        window.Foreground = resolvedText;
        AutomationProperties.SetHelpText(window, $"Appearance: {appearance.Appearance}; effective theme: {appearance.EffectiveTheme}");

        void Visit(DependencyObject parent)
        {
            var count = System.Windows.LogicalTreeHelper.GetChildren(parent);
            foreach (var child in count)
            {
                if (child is not DependencyObject dependency) continue;
                if (dependency is TextBlock block)
                {
                    block.Foreground = resolvedText;
                }
                if (dependency is Control control)
                {
                    var isAction = control is ButtonBase;
                    var isField = control is TextBoxBase or ComboBox or ListBox or DataGrid or DatePicker;
                    if (highContrast)
                    {
                        control.Foreground = isAction ? SystemColors.ControlTextBrush : SystemColors.WindowTextBrush;
                        if (isAction)
                        {
                            control.Background = SystemColors.ControlBrush;
                            control.BorderBrush = SystemColors.ControlTextBrush;
                        }
                        else if (isField)
                        {
                            control.Background = SystemColors.WindowBrush;
                            control.BorderBrush = SystemColors.WindowTextBrush;
                        }
                    }
                    else
                    {
                        control.Foreground = text;
                        if (isAction || isField)
                        {
                            control.Background = surface;
                            control.BorderBrush = border;
                        }
                    }
                }
                Visit(dependency);
            }
        }

        Visit(window);
        window.Resources[TextBrushKey] = resolvedText;
        window.Resources["M4AppearanceAccent"] = highContrast ? SystemColors.HighlightBrush : accent;
    }

    private static SolidColorBrush Brush(string value)
    {
        var color = (Color)ColorConverter.ConvertFromString(value);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
