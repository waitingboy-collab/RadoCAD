using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>G-кодът за C ос: преглед, запис като .nc и копиране.</summary>
public class GcodeWindow : Window
{
    public GcodeWindow(string title, string info, string code, string fileName)
    {
        Title = title;
        Width = 760; Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var text = new TextBox
        {
            Text = code,
            IsReadOnly = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 13,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            AcceptsReturn = true,
            Padding = new Thickness(6),
        };
        var head = new TextBlock { Text = info, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        var warn = new TextBlock
        {
            Text = "Проверете програмата на машината (нулата, посоката на пробиване и цикъла) с празен ход, преди да режете.",
            Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        };
        var save = new Button { Content = "💾 Запиши .nc…", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var copy = new Button { Content = "📋 Копирай", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        var close = new Button { Content = "Затвори", Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
        save.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog { Filter = "G-код (*.nc)|*.nc|Текст (*.txt)|*.txt|Всички файлове|*.*", FileName = fileName };
            if (dlg.ShowDialog(this) != true) return;
            // ASCII с CR LF — както го чакат контролерите
            File.WriteAllText(dlg.FileName, code.Replace("\n", "\r\n"), Encoding.ASCII);
            head.Text = info + $"\nЗаписан: {dlg.FileName}";
        };
        copy.Click += (_, _) => { try { Clipboard.SetText(code.Replace("\n", "\r\n")); } catch { } };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(save);
        buttons.Children.Add(copy);
        buttons.Children.Add(close);

        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(warn, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(warn);
        root.Children.Add(buttons);
        root.Children.Add(text);
        Content = root;
    }
}
