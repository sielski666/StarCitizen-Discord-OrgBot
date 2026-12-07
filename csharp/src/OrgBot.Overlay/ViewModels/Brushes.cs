using Avalonia.Data.Converters;
using Avalonia.Media;

namespace OrgBot.Overlay.ViewModels;

/// <summary>Small value converters used by the window.</summary>
public static class Brushes
{
    private static readonly IBrush Amber = Brush.Parse("#FFB547");
    private static readonly IBrush AmberLine = Brush.Parse("#59FFB547");
    private static readonly IBrush AmberFill = Brush.Parse("#17FFB547");
    private static readonly IBrush Cyan = Brush.Parse("#5CCAD6");
    private static readonly IBrush CyanLine = Brush.Parse("#805CCAD6");
    private static readonly IBrush Green = Brush.Parse("#4ADE80");
    private static readonly IBrush Line = Brush.Parse("#14FFFFFF");
    private static readonly IBrush Text = Brush.Parse("#ECEEF2");

    public static readonly IValueConverter MentionLine = new FuncValueConverter<bool, IBrush>(m => m ? AmberLine : Avalonia.Media.Brushes.Transparent);

    public static readonly IValueConverter MentionFill = new FuncValueConverter<bool, IBrush>(m => m ? AmberFill : Avalonia.Media.Brushes.Transparent);

    public static readonly IValueConverter ToastLine = new FuncValueConverter<bool, IBrush>(important => important ? AmberLine : CyanLine);

    public static readonly IValueConverter ToastDot = new FuncValueConverter<bool, IBrush>(important => important ? Amber : Cyan);

    /// <summary>Green while the overlay can be used, amber while clicks go through to the game.</summary>
    public static readonly IValueConverter ModeDot = new FuncValueConverter<bool, IBrush>(clickThrough => clickThrough ? Amber : Green);

    private static readonly IBrush SignalOff = Brush.Parse("#4D8E95A3");

    /// <summary>Signal meter bars: green while live, dim otherwise.</summary>
    public static readonly IValueConverter SignalBar = new FuncValueConverter<bool, IBrush>(live => live ? Green : SignalOff);

    public static readonly IValueConverter SignalText = new FuncValueConverter<bool, IBrush>(live => live ? Green : Amber);

    public static readonly IValueConverter MeText = new FuncValueConverter<bool, IBrush>(me => me ? Cyan : Text);

    public static readonly IValueConverter EmptyOpacity = new FuncValueConverter<bool, double>(empty => empty ? 0.55 : 1.0);

    public static IBrush Border => Line;
}
