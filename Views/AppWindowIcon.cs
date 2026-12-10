using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RadoCAD.Views;

internal static class AppWindowIcon
{
    static readonly ImageSource Icon = Load();

    static ImageSource Load()
    {
        var icon = BitmapFrame.Create(
            new Uri(Path.Combine(AppContext.BaseDirectory, "RadoCAD.ico"), UriKind.Absolute),
            BitmapCreateOptions.None,
            BitmapCacheOption.OnLoad);
        icon.Freeze();
        return icon;
    }

    public static ImageSource Image => Icon;

    public static void Apply(Window window) => window.Icon = Icon;
}
