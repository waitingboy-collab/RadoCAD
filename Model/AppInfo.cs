using SysAssembly = System.Reflection.Assembly;
using System.Reflection;

namespace RadoCAD.Model;

/// <summary>
/// Етап 0.51 — данни за програмата на ЕДНО място: автор, лиценз, контакти и адрес за проверка
/// за обновяване. Смяна на текст/телефон/сайт/адрес = само тук.
/// </summary>
public static class AppInfo
{
    public const string Name = "RadoCAD";
    public const string Author = "Радослав Чакъров";
    public const string Copyright = "© 2026 Радослав Чакъров. Всички права запазени.";

    public const string License =
        "Тази програма се предоставя с лиценз за ползване. Изходният код и правата върху " +
        "програмата остават собственост на автора. Копирането, разпространението и " +
        "препродажбата без писмено съгласие са забранени.";

    public const string Phone = "0878 929 083";
    public const string Email = "waitingboy@gmail.com";
    public const string Website = "https://waitingboy-collab.github.io/radoslav-portfolio";

    /// <summary>Публичното репо с инсталаторите (.msi).</summary>
    public const string ReleasesPage = "https://github.com/waitingboy-collab/radocad-releases/releases";

    /// <summary>
    /// Откъде се чете последната версия. По подразбиране — GitHub API на публичното репо.
    /// Може да е и version.json на сайт: {"version":"0.52.0","notes":"...","url":"https://.../RadoCAD-Setup-0.52.0.msi"}.
    /// В settings.json „UpdateUrl“ го заменя, без нова версия на програмата.
    /// </summary>
    public const string DefaultUpdateUrl = "https://api.github.com/repos/waitingboy-collab/radocad-releases/releases/latest";

    /// <summary>Таймаут на проверката за обновяване.</summary>
    public static readonly TimeSpan UpdateTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Текущата версия от сглобката (InformationalVersion без „+commit“), напр. „0.51.0“.</summary>
    public static string Version => VersionOf(SysAssembly.GetEntryAssembly() ?? typeof(AppInfo).Assembly);

    public static string VersionOf(SysAssembly asm)
    {
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            int plus = info.IndexOf('+');
            return plus >= 0 ? info[..plus] : info;
        }
        var v = asm.GetName().Version;
        return v == null ? "0.0.0" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
    }
}
