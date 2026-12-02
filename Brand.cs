using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sezryn.Editor;

namespace Sezryn;

/// <summary>Brend və məhsul adı. Adı dəyişəndə csproj-dakı ProductName ilə birlikdə dəyişin.</summary>
public static class Brand
{
    public const string Company = "KORBELYN SYSTEMS";
    /// <summary>%APPDATA% və %LOCALAPPDATA% altında qovluq adı.</summary>
    public const string DataFolder = "Korbelyn";

    public static string Roaming => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), DataFolder, Product);
    public static string Local => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataFolder, Product);

    /// <summary>Köhnə şirkət adı ilə saxlanmış ayarlar (SQL bağlantıları) yeni qovluğa köçürülür.</summary>
    public static void MoveOldSettings() => MoveOldSettings(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    internal static void MoveOldSettings(string roaming, string local)
    {
        foreach (var root in new[] { roaming, local })
        {
            var target = Path.Combine(root, DataFolder, Product);
            var old = Path.Combine(root, "ORBYN", Product);
            try
            {
                if (!Directory.Exists(old) || Directory.Exists(target)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Directory.Move(old, target);
                var parent = Path.GetDirectoryName(old)!;
                if (!Directory.EnumerateFileSystemEntries(parent).Any()) Directory.Delete(parent);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
    public const string Product = "Sezryn";

    public static ImageSource Load(string file)
    {
        using var stream = typeof(Brand).Assembly.GetManifestResourceStream("Brand." + file)!;
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    /// <summary>Yazı açıq rəngdədir, yalnız tünd fonda işlədilir.</summary>
    public static FrameworkElement Header()
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(8, 6, 14, 6), ToolTip = $"{Product} Code Editor, istehsalçı: {Company}",
        };
        row.Children.Add(Picture("sezryn-mark.png", 42));
        var word = Picture("sezryn-wordmark.png", 34);
        word.Margin = new Thickness(6, 2, 0, 0);
        row.Children.Add(word);
        return row;
    }

    /// <summary>Aşağı küncdə istehsalçı nişanı.</summary>
    public static FrameworkElement Maker()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 2, 10, 2), ToolTip = $"İstehsalçı: {Company}" };
        row.Children.Add(Picture("korbelyn-mark.png", 24));
        var word = Picture("korbelyn-wordmark.png", 19);
        word.Margin = new Thickness(5, 0, 7, 0);
        row.Children.Add(word);
        row.Children.Add(new TextBlock { Text = "məhsulu", Foreground = Theme.Muted, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    static Image Picture(string file, double height)
    {
        var image = new Image { Source = Load(file), Height = height, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }
}
