using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>
/// „Има нова версия“: версията и бележките. От 0.74 „Свали и инсталирай“ сваля инсталатора с ход и отказ,
/// проверява го (размер, SHA-256, MSI) и подава пътя на <c>install</c> — главният прозорец пита за незаписаните
/// промени, затваря RadoCAD и пуска инсталирането. „В браузъра“ — както преди: отваря линка.
/// </summary>
public class UpdateWindow : Window
{
    CancellationTokenSource? cts;

    public UpdateWindow(ReleaseInfo rel, string current, Func<string, bool>? install = null)
    {
        AppWindowIcon.Apply(this);
        Title = "Има нова версия на RadoCAD";
        Width = 560; Height = 470;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        var grey = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
        bool canInstall = install != null && UpdateInstall.CanInstall(rel);

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(new TextBlock { Text = $"Нова версия: {rel.Version}", FontSize = 18, FontWeight = FontWeights.SemiBold });
        head.Children.Add(new TextBlock { Text = $"Вашата версия: {current}", Foreground = grey });
        head.Children.Add(new TextBlock { Text = "Бележки:", Margin = new Thickness(0, 10, 0, 2) });
        var notes = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(rel.Notes) ? "(няма бележки)" : rel.Notes,
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(6),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        string size = rel.Size is long b ? $" ({b / 1048576.0:0.#} МБ)" : "";
        var hint = new TextBlock
        {
            Text = canInstall
                ? $"„Свали и инсталирай“ сваля инсталатора{size}, проверява го, затваря RadoCAD (ще ви пита за незаписаните промени), " +
                  "инсталира новата версия и я отваря. Windows ще поиска права на администратор. Лицензът и настройките остават."
                : "„В браузъра“ отваря инсталатора (.msi). След свалянето затворете RadoCAD и стартирайте файла.",
            TextWrapping = TextWrapping.Wrap, Foreground = grey, Margin = new Thickness(0, 8, 0, 0),
        };
        var bar = new ProgressBar { Height = 14, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };

        Button Btn(string text, bool main = false) => new()
        {
            Content = text, MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0),
            FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal,
        };
        var installBtn = Btn("Свали и инсталирай", true);
        var browser = Btn("В браузъра", !canInstall);
        var close = Btn("Затвори");
        close.Margin = new Thickness(0);
        close.IsCancel = true;
        (canInstall ? installBtn : browser).IsDefault = true;
        browser.Click += (_, _) => { AboutWindow.OpenUrl(rel.DownloadUrl); Close(); };
        close.Click += (_, _) => { if (cts != null) cts.Cancel(); else Close(); };
        Closing += (_, e) => { if (cts != null) { cts.Cancel(); e.Cancel = true; } };   // първо спира свалянето

        installBtn.Click += async (_, _) =>
        {
            installBtn.IsEnabled = browser.IsEnabled = false;
            close.Content = "Откажи";
            bar.Value = 0;
            bar.Visibility = status.Visibility = Visibility.Visible;
            status.Foreground = Brushes.Black;
            status.Text = "Сваляне…";
            cts = new CancellationTokenSource();
            string? path = null;
            try
            {
                var prog = new Progress<double>(f => { bar.Value = f; status.Text = $"Сваляне… {f * 100:0} %"; });
                path = await UpdateInstall.DownloadAsync(rel, prog, cts.Token);
                status.Text = "Свалено и проверено.";
            }
            catch (OperationCanceledException) { status.Text = "Свалянето е отказано."; }
            catch (UpdateException ex) { status.Foreground = Brushes.Firebrick; status.Text = ex.Message; }
            catch (Exception ex) { status.Foreground = Brushes.Firebrick; status.Text = "Свалянето не успя: " + ex.Message; }
            finally
            {
                cts.Dispose();
                cts = null;
                close.Content = "Затвори";
            }
            if (path != null && install!(path)) { Close(); return; }
            if (path == null) bar.Visibility = Visibility.Collapsed;
            installBtn.IsEnabled = browser.IsEnabled = true;
            if (path != null) status.Text = "Инсталирането е отложено — натиснете „Свали и инсталирай“, когато сте готови.";
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        if (canInstall) buttons.Children.Add(installBtn);
        buttons.Children.Add(browser);
        buttons.Children.Add(close);

        var bottom = new StackPanel();
        bottom.Children.Add(hint);
        bottom.Children.Add(bar);
        bottom.Children.Add(status);
        bottom.Children.Add(buttons);
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(bottom);
        root.Children.Add(notes);
        Content = root;
    }
}
