using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Етап 0.51 — „Има нова версия“: версията, бележките и „Свали“ (отваря .msi в браузъра; програмата не инсталира сама).</summary>
public class UpdateWindow : Window
{
    public UpdateWindow(ReleaseInfo rel, string current)
    {
        AppWindowIcon.Apply(this);
        Title = "Има нова версия на RadoCAD";
        Width = 560; Height = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(new TextBlock { Text = $"Нова версия: {rel.Version}", FontSize = 18, FontWeight = FontWeights.SemiBold });
        head.Children.Add(new TextBlock { Text = $"Вашата версия: {current}", Foreground = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B)) });
        head.Children.Add(new TextBlock { Text = "Бележки:", Margin = new Thickness(0, 10, 0, 2) });
        var notes = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(rel.Notes) ? "(няма бележки)" : rel.Notes,
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(6),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var hint = new TextBlock
        {
            Text = "„Свали“ отваря инсталатора (.msi) в браузъра. След свалянето затворете RadoCAD и стартирайте файла.",
            TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B)), Margin = new Thickness(0, 8, 0, 0),
        };
        var download = new Button { Content = "Свали", MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsDefault = true, FontWeight = FontWeights.SemiBold };
        var close = new Button { Content = "Затвори", MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
        download.Click += (_, _) => { AboutWindow.OpenUrl(rel.DownloadUrl); Close(); };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(download);
        buttons.Children.Add(close);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(hint, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(buttons);
        root.Children.Add(hint);
        root.Children.Add(notes);
        Content = root;
    }
}
