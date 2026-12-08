using System.Windows;
using System.Windows.Media;

namespace Harness.Desktop;

/// <summary>
/// Shared high-contrast-aware visual palette for the Frankenstein Harness WPF shell.
/// Normal mode retains the warm canvas (#FBFCF8), charcoal text (#1E241E, ~15.5:1 contrast),
/// muted metadata (#4A5248, ~7.7:1 contrast), and deep green accent (#145C42, ~7.9:1 contrast).
/// Windows High Contrast mode switches automatically to SystemColors brushes.
/// </summary>
internal sealed class ThemePalette
{
    public Brush Canvas { get; private set; } = Brushes.White;
    public Brush Surface { get; private set; } = Brushes.White;
    public Brush Rail { get; private set; } = Brushes.WhiteSmoke;
    public Brush Border { get; private set; } = Brushes.Gray;
    public Brush Text { get; private set; } = Brushes.Black;
    public Brush Muted { get; private set; } = Brushes.DimGray;
    public Brush Accent { get; private set; } = Brushes.DarkGreen;
    public Brush AccentSurface { get; private set; } = Brushes.Honeydew;
    public Brush WarningSurface { get; private set; } = Brushes.LemonChiffon;
    public Brush WarningText { get; private set; } = Brushes.DarkGoldenrod;

    public ThemePalette() => Refresh();

    public void Refresh()
    {
        if (SystemParameters.HighContrast)
        {
            Canvas = SystemColors.WindowBrush;
            Surface = SystemColors.WindowBrush;
            Rail = SystemColors.ControlBrush;
            Border = SystemColors.WindowTextBrush;
            Text = SystemColors.WindowTextBrush;
            Muted = SystemColors.WindowTextBrush;
            Accent = SystemColors.HighlightBrush;
            AccentSurface = SystemColors.HighlightBrush;
            WarningSurface = SystemColors.ControlBrush;
            WarningText = SystemColors.WindowTextBrush;
            return;
        }

        Canvas = Frozen(251, 252, 248);       // #FBFCF8 warm canvas
        Surface = Frozen(255, 255, 255);      // #FFFFFF card/header surface
        Rail = Frozen(239, 243, 234);         // #EFF3EA soft sage navigation rail
        Border = Frozen(208, 214, 202);       // #D0D6CA subtle border
        Text = Frozen(30, 36, 30);            // #1E241E charcoal (>= 15:1 on canvas)
        Muted = Frozen(74, 82, 72);           // #4A5248 muted charcoal (>= 7.5:1 on canvas)
        Accent = Frozen(20, 92, 66);          // #145C42 deep harness green (>= 7.9:1 on white)
        AccentSurface = Frozen(228, 241, 234);// #E4F1EA active pill tint
        WarningSurface = Frozen(253, 244, 224);// #FDF4E0 archived/attention banner
        WarningText = Frozen(116, 66, 16);    // #744210 high-contrast amber-brown (>= 7:1)
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
