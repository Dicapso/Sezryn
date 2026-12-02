using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Sezryn.Analysis;

namespace Sezryn.Editor;

/// <summary>Sezryn palitrası: loqonun göy, firuzəyi, bənövşəyi və mərcan rəngləri. Styles.xaml da buradan oxuyur.</summary>
public static class Theme
{
    // səthlər
    public static readonly Brush Back = B("#0A121E"), Panel = B("#101B2B"), Button = B("#1C2B45"), Hover = B("#294066"),
        Line = B("#2B3E5E"), Thumb = B("#4A618A");
    // mətn
    public static readonly Brush Text = B("#E6F3FC"), Muted = B("#8FA5BF"), OnPrimary = B("#FFFFFF");
    // brend
    public static readonly Brush Accent = B("#21CEED"), Violet = B("#7E3EE3"), Primary = G("#1C62D8", "#7E3EE3"),
        Border = G("#21CEED", "#9B3CE1"), Selection = B("#3D6FE8"), Match = B("#339B3CE1"), MatchCurrent = B("#779B3CE1");
    // vəziyyət: brend rənglərindən seçilməlidir
    public static readonly Brush Error = B("#FF667A"), Warning = B("#FFC95C"), Good = B("#5FE0A0");
    // kod
    public static readonly Brush Key = B("#B991FF"), Str = B("#F2A381"), Num = B("#F38BC9"), Com = B("#7890AD"), Sym = B("#55CFEA");

    public static Brush For(Kind kind) => kind switch
    {
        Kind.Keyword => Key, Kind.String => Str, Kind.Text => Text, Kind.Number => Num, Kind.Comment => Com, Kind.Symbol => Sym, _ => Text,
    };

    public static ResourceDictionary LoadStyles()
    {
        using var stream = typeof(Theme).Assembly.GetManifestResourceStream("Sezryn.Styles.xaml")!;
        return (ResourceDictionary)XamlReader.Load(stream);
    }

    /// <summary>TextBox-un standart menyusu ağdır və stil qəbul etmir.</summary>
    public static ContextMenu EditMenu(IInputElement target)
    {
        var menu = new ContextMenu();
        void Add(string title, string keys, RoutedUICommand command) =>
            menu.Items.Add(new MenuItem { Header = title, InputGestureText = keys, Command = command, CommandTarget = target });
        Add("Geri al", "Ctrl+Z", ApplicationCommands.Undo);
        Add("Təkrar et", "Ctrl+Y", ApplicationCommands.Redo);
        Add("Kəs", "Ctrl+X", ApplicationCommands.Cut);
        Add("Köçür", "Ctrl+C", ApplicationCommands.Copy);
        Add("Yapışdır", "Ctrl+V", ApplicationCommands.Paste);
        Add("Hamısını seç", "Ctrl+A", ApplicationCommands.SelectAll);
        return menu;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    /// <summary>Windows 10 2004+ tünd başlıq. Köhnə sistemdə sadəcə təsir etmir.</summary>
    public static void DarkTitleBar(Window window)
    {
        var on = 1;
        DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 20, ref on, sizeof(int));
    }

    static Brush B(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    static Brush G(string from, string to)
    {
        var brush = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(from), (Color)ColorConverter.ConvertFromString(to), 0);
        brush.Freeze();
        return brush;
    }
}
