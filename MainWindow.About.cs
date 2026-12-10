using System.Windows;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>
/// Етап 0.51 — „За програмата“ (ABOUT) и проверка за обновяване (UPDATE).
/// Проверката чете публичния адрес от AppInfo (или settings.json „UpdateUrl“), сравнява версиите и при
/// по-нова показва бележките с бутон „Свали“ — само отваря линка към .msi в браузъра.
/// </summary>
public partial class MainWindow
{
    bool updateBusy;

    void InitAbout()
    {
        UpdateOnStartMenuItem.IsChecked = settings.CheckUpdatesOnStart;
    }

    void ShowAbout()
    {
        var w = new AboutWindow(owner => CheckForUpdates(owner, silent: false), settings.CheckUpdatesOnStart, SetCheckOnStart) { Owner = this };
        w.ShowDialog();
    }

    void SetCheckOnStart(bool on)
    {
        settings.CheckUpdatesOnStart = on;
        settings.Save();
        UpdateOnStartMenuItem.IsChecked = on;
    }

    /// <summary>
    /// Проверка за обновяване. silent = при стартиране: съобщава САМО при нова версия.
    /// Иначе: „Използвате последната версия.“ или „Проверката не успя…“ (без грешка).
    /// </summary>
    async Task CheckForUpdates(Window owner, bool silent)
    {
        if (updateBusy) return;
        updateBusy = true;
        try
        {
            if (!silent) Canvas2D.ShowMessage("Проверка за обновяване…");
            var current = AppInfo.Version;
            var r = await UpdateCheck.CheckAsync(settings.UpdateUrl, current);
            if (!owner.IsLoaded) owner = this;
            switch (r.Status)
            {
                case Model.UpdateStatus.Newer:
                    new UpdateWindow(r.Release!, current) { Owner = owner }.ShowDialog();
                    break;
                case Model.UpdateStatus.UpToDate when !silent:
                    Canvas2D.ShowMessage("Използвате последната версия.");
                    MessageBox.Show(owner, $"Използвате последната версия ({current}).", "Проверка за обновяване", MessageBoxButton.OK, MessageBoxImage.Information);
                    break;
                case Model.UpdateStatus.Failed when !silent:
                    Canvas2D.ShowMessage("Проверката не успя, опитайте по-късно.");
                    MessageBox.Show(owner, "Проверката не успя, опитайте по-късно.", "Проверка за обновяване", MessageBoxButton.OK, MessageBoxImage.Information);
                    break;
            }
        }
        catch { /* проверката никога не бива да пречи на работата */ }
        finally { updateBusy = false; }
    }

    void About_Click(object sender, RoutedEventArgs e) => ShowAbout();
    async void Update_Click(object sender, RoutedEventArgs e) => await CheckForUpdates(this, silent: false);
    void UpdateOnStart_Click(object sender, RoutedEventArgs e) => SetCheckOnStart(UpdateOnStartMenuItem.IsChecked);
}
