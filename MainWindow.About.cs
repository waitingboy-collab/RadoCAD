using System.Windows;
using RadoCAD.Model;
using RadoCAD.Views;

namespace RadoCAD;

/// <summary>
/// Етап 0.51 — „За програмата“ (ABOUT) и проверка за обновяване (UPDATE).
/// Проверката чете публичния адрес от AppInfo (или settings.json „UpdateUrl“), сравнява версиите и при
/// по-нова показва бележките; от 0.74 „Свали и инсталирай“ сваля, проверява и инсталира новата версия (UpdateInstall).
/// </summary>
public partial class MainWindow
{
    bool updateBusy;

    void InitAbout()
    {
        UpdateOnStartMenuItem.IsChecked = settings.CheckUpdatesOnStart;
        LicenseStore.Machine = MachineIdReader.Get();
        RefreshLicense();
    }

    /// <summary>0.60 — помни дали програмата е активирана (за заглавието и проверките).</summary>
    bool licensed = true;

    void RefreshLicense()
    {
        licensed = LicenseGate.Allows(LicenseStore.Current(), LicensePublicKey.Spki);
        UpdateTitle();
    }

    /// <summary>
    /// 0.60 — записът, износът, печатът и G-кодът изискват активиране. Ако няма лиценз, предлага активиране
    /// и връща true само ако след това програмата е активирана.
    /// </summary>
    bool RequireLicense(string action)
    {
        RefreshLicense();
        if (licensed) return true;
        var r = MessageBox.Show(this, LicenseGate.Prompt(LicenseStore.Current(), action), "Активиране на RadoCAD",
            MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (r == MessageBoxResult.Yes) ShowAbout();
        return licensed;
    }

    /// <summary>При стартиране: след тихата проверка на заявката, ако програмата не е активирана — предлага активиране.</summary>
    async Task StartupLicense()
    {
        await SyncActivation(this, silent: true);
        RefreshLicense();
        if (licensed) return;
        var r = MessageBox.Show(this, LicenseGate.Prompt(LicenseStore.Current(), null), "Активиране на RadoCAD",
            MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (r == MessageBoxResult.Yes) ShowAbout();
    }

    void ShowAbout()
    {
        var w = new AboutWindow(owner => CheckForUpdates(owner, silent: false), settings.CheckUpdatesOnStart, SetCheckOnStart,
            owner => SyncActivation(owner, silent: false)) { Owner = this };
        w.ShowDialog();
        RefreshLicense();
    }

    bool activationBusy;

    /// <summary>
    /// 0.60 — пита сървъра за изпратената заявка за активиране. silent = при стартиране: съобщава само ако
    /// заявката току-що е одобрена, отказана или лицензът е отнет.
    /// </summary>
    async Task<ActivationResult> SyncActivation(Window owner, bool silent)
    {
        if (activationBusy) return ActivationResult.Failed;
        activationBusy = true;
        try
        {
            var state = ActivationState.Load();
            string before = state?.LastStatus ?? "";
            var r = await Activation.SyncAsync(ActivationConfig.Url, ActivationConfig.AnonKey, state, LicenseStore.Machine ?? "",
                LicensePublicKey.Spki, AppInfo.Version, DateOnly.FromDateTime(DateTime.Today));
            if (!owner.IsLoaded) owner = this;
            bool changed = state != null && state.LastStatus != before;
            string? msg = r switch
            {
                ActivationResult.Approved when changed || !silent => "Програмата е активирана. " + LicenseStore.Current().Text,
                ActivationResult.Rejected when changed || !silent => state!.Text,
                ActivationResult.Revoked when changed || !silent => LicenseStore.Current().Text + (state!.Note.Length > 0 ? "\n" + state.Note : ""),
                ActivationResult.Pending when !silent => state!.Text,
                ActivationResult.BadKey when !silent => "Сървърът върна ключ, който не е валиден за този компютър. Свържете се с автора.",
                ActivationResult.Failed when !silent => "Няма връзка със сървъра за активиране. Опитайте по-късно.",
                ActivationResult.NoRequest when !silent => "Няма изпратена заявка за активиране от този компютър.",
                ActivationResult.NotConfigured when !silent => "Онлайн активирането още не е настроено в тази версия.",
                _ => null,
            };
            if (msg != null) MessageBox.Show(owner, msg, "Активиране", MessageBoxButton.OK, r is ActivationResult.Approved ? MessageBoxImage.Information : MessageBoxImage.Warning);
            return r;
        }
        catch { return ActivationResult.Failed; }
        finally { activationBusy = false; }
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
                    new UpdateWindow(r.Release!, current, InstallUpdate) { Owner = owner }.ShowDialog();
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

    /// <summary>
    /// 0.74 — инсталатор, свален и проверен от UpdateWindow: пита за незаписаните промени, пуска скрития PowerShell
    /// (изчаква RadoCAD да се затвори, msiexec, после отваря програмата отново) и затваря RadoCAD. False = отложено.
    /// </summary>
    bool InstallUpdate(string msi)
    {
        if (!ConfirmDiscard()) return false;
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
        {
            MessageBox.Show(this, "Не е ясно откъде е стартиран RadoCAD — стартирайте инсталатора ръчно:\n" + msi, "Обновяване", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        try { UpdateInstall.Launch(msi, exe, Environment.ProcessId); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Инсталирането не може да започне:\n" + ex.Message + "\n\nИнсталаторът е тук:\n" + msi, "Обновяване", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        dirty = false;   // потребителят вече е решил за промените
        Canvas2D.ShowMessage("Инсталиране на новата версия — RadoCAD ще се отвори отново.");
        Dispatcher.BeginInvoke(() => { Close(); Application.Current.Shutdown(); });
        return true;
    }

    void About_Click(object sender, RoutedEventArgs e) => ShowAbout();
    async void Update_Click(object sender, RoutedEventArgs e) => await CheckForUpdates(this, silent: false);
    void UpdateOnStart_Click(object sender, RoutedEventArgs e) => SetCheckOnStart(UpdateOnStartMenuItem.IsChecked);
}
