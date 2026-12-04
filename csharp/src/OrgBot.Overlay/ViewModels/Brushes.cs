using Avalonia.Data.Converters;
using Avalonia.Media;

namespace OrgBot.Overlay.ViewModels;

/// <summary>Small value converters used by the window.</summary>
public static class Brushes
{
    private static readonly IBrush Amber = Brush.Parse("#F2A93B");
    private static readonly IBrush AmberFill = Brush.Parse("#1FF2A93B");
    private static readonly IBrush Cyan = Brush.Parse("#2BD4FF");
    private static readonly IBrush Line = Brush.Parse("#3329C6EE");
    private static readonly IBrush Text = Brush.Parse("#D6ECF7");

    public static readonly IValueConverter MentionLine = new FuncValueConverter<bool, IBrush>(m => m ? Amber : Avalonia.Media.Brushes.Transparent);

    public static readonly IValueConverter MentionFill = new FuncValueConverter<bool, IBrush>(m => m ? AmberFill : Avalonia.Media.Brushes.Transparent);

    public static readonly IValueConverter ToastLine = new FuncValueConverter<bool, IBrush>(important => important ? Amber : Cyan);

    public static readonly IValueConverter MeText = new FuncValueConverter<bool, IBrush>(me => me ? Cyan : Text);

    public static readonly IValueConverter EmptyOpacity = new FuncValueConverter<bool, double>(empty => empty ? 0.55 : 1.0);

    public static IBrush Border => Line;
}
