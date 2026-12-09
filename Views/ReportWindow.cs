using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace RadoCAD.Views;

/// <summary>Текстов отчет: преглед с равноширок шрифт, копиране и запис като .txt.</summary>
public class ReportWindow : Window
{
    public ReportWindow(string title, string head, string text, string fileName, bool ok)
    {
        AppWindowIcon.Apply(this);
        Title = title;
        Width = 860; Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        var top = new TextBlock
        {
            Text = head, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
            Foreground = ok ? new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A)) : new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)),
            FontWeight = FontWeights.SemiBold,
        };
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 12.5, Padding = new Thickness(6),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var save = new Button { Content = "💾 Запиши .txt…", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        var copy = new Button { Content = "📋 Копирай", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        var close = new Button { Content = "Затвори", Padding = new Thickness(12, 4, 12, 4), IsCancel = true, IsDefault = true };
        save.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog { Filter = "Текст (*.txt)|*.txt|Всички файлове|*.*", FileName = fileName };
            if (dlg.ShowDialog(this) == true) File.WriteAllText(dlg.FileName, head + "\r\n\r\n" + text.Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(true));
        };
        copy.Click += (_, _) => { try { Clipboard.SetText(head + "\r\n\r\n" + text); } catch { } };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var b in new[] { save, copy, close }) buttons.Children.Add(b);
        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(buttons);
        root.Children.Add(box);
        Content = root;
    }
}
