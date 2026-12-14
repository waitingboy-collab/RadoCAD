using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using RadoCAD.Model;

namespace RadoCAD.Views;

/// <summary>Етап 0.51 — „За програмата“ (ABOUT): версия, автор, лиценз, контакти, проверка за обновяване.</summary>
public class AboutWindow : Window
{
    static readonly Brush Secondary = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
    static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
    static readonly Brush Good = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
    static readonly Brush Warn = new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09));

    /// <param name="checkNow">„Провери за обновяване“ — пуска проверката (прозорецът остава отворен).</param>
    /// <param name="checkOnStart">Текущата настройка „Проверявай при стартиране“.</param>
    /// <param name="setCheckOnStart">Записва настройката.</param>
    public AboutWindow(Func<Window, Task> checkNow, bool checkOnStart, Action<bool> setCheckOnStart)
    {
        AppWindowIcon.Apply(this);
        Title = "За програмата";
        Width = 520; SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var text = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
        text.Children.Add(new TextBlock { Text = AppInfo.Name, FontSize = 24, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = "Версия " + AppInfo.Version, Foreground = Secondary, Margin = new Thickness(0, 0, 0, 10) });
        text.Children.Add(new TextBlock { Text = "Автор и собственик: " + AppInfo.Author });
        text.Children.Add(new TextBlock { Text = AppInfo.Copyright, Margin = new Thickness(0, 0, 0, 10) });
        text.Children.Add(new TextBlock { Text = AppInfo.License, TextWrapping = TextWrapping.Wrap, Foreground = Secondary, Margin = new Thickness(0, 0, 0, 10) });

        // 0.60 — лицензионен ключ
        var licText = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        void ShowLicense()
        {
            var c = LicenseStore.Current();
            licText.Text = c.Text;
            licText.Foreground = c.Ok ? Good : Warn;
        }
        ShowLicense();
        var enter = new Button { Content = "Въведи лицензионен ключ…", Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
        enter.Click += (_, _) =>
        {
            var key = ParamDialog.AskText(this, "Лицензионен ключ", "Поставете ключа, който сте получили (започва с RCAD1-):", LicenseStore.Load() ?? "");
            if (string.IsNullOrWhiteSpace(key)) return;
            var c = LicenseKey.Verify(key, LicensePublicKey.Spki, AppInfo.Version, DateOnly.FromDateTime(DateTime.Today));
            if (c.Status is LicenseStatus.Invalid or LicenseStatus.NoPublicKey)
            {
                MessageBox.Show(this, c.Text, "Лицензионен ключ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try { LicenseStore.Save(key); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Ключът не може да се запише: " + ex.Message, "Лицензионен ключ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ShowLicense();
            MessageBox.Show(this, c.Text, "Лицензионен ключ", MessageBoxButton.OK, c.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        };
        text.Children.Add(new TextBlock { Text = "Лиценз", FontWeight = FontWeights.SemiBold });
        text.Children.Add(licText);
        text.Children.Add(enter);
        text.Children.Add(new TextBlock { Text = "Контакт", FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = "Телефон: " + AppInfo.Phone });
        text.Children.Add(LinkLine("Имейл: ", AppInfo.Email, "mailto:" + AppInfo.Email));
        text.Children.Add(LinkLine("Сайт: ", AppInfo.Website.Replace("https://", ""), AppInfo.Website));

        var startBox = new CheckBox { Content = "Проверявай за обновяване при стартиране", IsChecked = checkOnStart, Margin = new Thickness(0, 12, 0, 0) };
        startBox.Click += (_, _) => setCheckOnStart(startBox.IsChecked == true);
        text.Children.Add(startBox);

        var icon = new Image { Source = AppWindowIcon.Image, Width = 64, Height = 64, VerticalAlignment = VerticalAlignment.Top };
        var top = new DockPanel { Margin = new Thickness(20, 20, 20, 12) };
        DockPanel.SetDock(icon, Dock.Left);
        top.Children.Add(icon);
        top.Children.Add(text);

        var check = new Button { Content = "Провери за обновяване", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        var ok = new Button { Content = "OK", MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), IsDefault = true, IsCancel = true };
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            check.Content = "Проверка…";
            try { await checkNow(this); }
            finally { check.Content = "Провери за обновяване"; check.IsEnabled = true; }
        };
        ok.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 0, 20, 16) };
        buttons.Children.Add(check);
        buttons.Children.Add(ok);

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(top);
        Content = root;
    }

    static TextBlock LinkLine(string label, string text, string url)
    {
        var link = new Hyperlink(new Run(text)) { NavigateUri = new Uri(url), Foreground = Accent };
        link.RequestNavigate += (_, e) => { OpenUrl(e.Uri.AbsoluteUri); e.Handled = true; };
        var tb = new TextBlock();
        tb.Inlines.Add(new Run(label));
        tb.Inlines.Add(link);
        return tb;
    }

    /// <summary>Отваря адрес в браузъра / пощенската програма по подразбиране.</summary>
    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* няма програма за този адрес — тихо */ }
    }
}
