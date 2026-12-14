using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using RadoCAD.Model;

namespace RadoCAD.KeyGen;

/// <summary>
/// Генератор на лицензионни ключове за RadoCAD — само за автора.
///
/// Частният ключ (private.pem) се пази в %USERPROFILE%\RadoCAD-keys (или --keys / RADOCAD_KEYS_DIR).
/// Той НИКОГА не се качва в GitHub и не се праща на никого: който го има, може да прави ключове.
/// Направете резервно копие (флашка), защото без него старите ключове не могат да се подновяват.
///
///   init  [--repo &lt;папка на RadoCAD&gt;]             — създава двойката ключове (веднъж) и записва публичния в програмата
///   new   --name "Фирма" [--expires 2027-12-31 | --days 365] [--max-version 0.99 | *]
///   verify &lt;ключ&gt; [--version 0.60]
///   (без параметри — меню)
/// </summary>
public static class Program
{
    static string keysDir = Environment.GetEnvironmentVariable("RADOCAD_KEYS_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "RadoCAD-keys");

    static string PrivatePath => Path.Combine(keysDir, "private.pem");
    static string RegistryPath => Path.Combine(keysDir, "licenses.csv");

    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try { Console.InputEncoding = Encoding.UTF8; } catch { }
        try
        {
            var a = Args(args);
            if (a.TryGetValue("--keys", out var k)) keysDir = k;
            if (args.Length == 0) return Menu();
            return args[0].ToLowerInvariant() switch
            {
                "init" => Init(a.GetValueOrDefault("--repo")),
                "new" => New(a.GetValueOrDefault("--name"), a.GetValueOrDefault("--expires"), a.GetValueOrDefault("--days"), a.GetValueOrDefault("--max-version") ?? "*"),
                "verify" => Verify(args.Length > 1 ? args[1] : null, a.GetValueOrDefault("--version")),
                _ => Usage(),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Грешка: " + ex.Message);
            return 1;
        }
    }

    static Dictionary<string, string> Args(string[] args)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i].StartsWith("--")) d[args[i]] = args[i + 1];
        return d;
    }

    static int Usage()
    {
        Console.WriteLine("""
            RadoCAD — генератор на лицензионни ключове
              init  [--repo <папка на RadoCAD>]
              new   --name "Фирма" [--expires 2027-12-31 | --days 365] [--max-version 0.99 | *]
              verify <ключ> [--version 0.60]
            """);
        return 2;
    }

    // ---------- меню ----------

    static int Menu()
    {
        while (true)
        {
            Console.WriteLine();
            Console.WriteLine("RadoCAD — лицензионни ключове");
            Console.WriteLine($"Папка с ключовете: {keysDir}");
            Console.WriteLine("  1  Нов лицензионен ключ");
            Console.WriteLine("  2  Провери ключ");
            Console.WriteLine("  3  Първоначална настройка (двойка ключове)");
            Console.WriteLine("  4  Списък на издадените ключове");
            Console.WriteLine("  0  Изход");
            Console.Write("> ");
            switch (Console.ReadLine()?.Trim())
            {
                case "1":
                    var name = Ask("На кого (фирма или име)");
                    var exp = Ask("Валиден до (ГГГГ-ММ-ДД, празно = безсрочно)");
                    var ver = Ask("До версия (напр. 0.99, празно = всички)");
                    New(name, string.IsNullOrWhiteSpace(exp) ? null : exp, null, string.IsNullOrWhiteSpace(ver) ? "*" : ver);
                    break;
                case "2":
                    Verify(Ask("Ключ"), null);
                    break;
                case "3":
                    Init(Ask("Папка на RadoCAD (празно = само ключовете)") is { Length: > 0 } r ? r : null);
                    break;
                case "4":
                    Console.WriteLine(File.Exists(RegistryPath) ? File.ReadAllText(RegistryPath) : "Още няма издадени ключове.");
                    break;
                case "0" or null:
                    return 0;
            }
        }
    }

    static string Ask(string label)
    {
        Console.Write(label + ": ");
        return Console.ReadLine()?.Trim() ?? "";
    }

    // ---------- команди ----------

    static int Init(string? repo)
    {
        Directory.CreateDirectory(keysDir);
        string spki;
        if (File.Exists(PrivatePath))
        {
            Console.WriteLine($"Двойката ключове вече съществува: {PrivatePath} (не се презаписва).");
            spki = LicenseKey.PublicFromPrivate(LoadPrivate());
        }
        else
        {
            var (pem, pub) = LicenseKey.NewKeyPair();
            File.WriteAllText(PrivatePath, pem);
            spki = pub;
            Console.WriteLine($"Създаден частен ключ: {PrivatePath}");
            Console.WriteLine("ВАЖНО: не го качвайте в GitHub и не го пращайте на никого. Направете резервно копие на флашка.");
        }
        Console.WriteLine();
        Console.WriteLine("Публичен ключ (влиза в програмата):");
        Console.WriteLine(spki);
        if (repo != null)
        {
            var file = Path.Combine(repo, "Model", "LicensePublicKey.cs");
            if (!File.Exists(file)) throw new FileNotFoundException("Няма такъв файл — проверете папката на RadoCAD.", file);
            var text = File.ReadAllText(file);
            var updated = System.Text.RegularExpressions.Regex.Replace(text, "public const string Spki = \"[^\"]*\";", $"public const string Spki = \"{spki}\";");
            File.WriteAllText(file, updated);
            Console.WriteLine($"Записан в {file} — компилирайте и издайте новата версия.");
        }
        return 0;
    }

    static ECDsa LoadPrivate()
    {
        if (!File.Exists(PrivatePath)) throw new FileNotFoundException("Няма частен ключ — първо „init“ (точка 3 в менюто).", PrivatePath);
        var k = ECDsa.Create();
        k.ImportFromPem(File.ReadAllText(PrivatePath));
        return k;
    }

    static int New(string? name, string? expires, string? days, string maxVersion)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Липсва име (--name).");
        DateOnly? exp = null;
        if (!string.IsNullOrWhiteSpace(expires))
            exp = DateOnly.ParseExact(expires, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        else if (int.TryParse(days, out int d) && d > 0)
            exp = DateOnly.FromDateTime(DateTime.Today.AddDays(d));
        var today = DateOnly.FromDateTime(DateTime.Today);

        Directory.CreateDirectory(keysDir);
        int n = File.Exists(RegistryPath) ? File.ReadAllLines(RegistryPath).Length : 1;
        var id = $"{today:yyyyMMdd}-{n:000}";
        var info = new LicenseInfo(name.Trim(), today, exp, maxVersion.Trim(), id);

        using var key = LoadPrivate();
        var lic = LicenseKey.Sign(info, key);

        // проверка веднага с публичния ключ — ключът трябва да мине
        var check = LicenseKey.Verify(lic, LicenseKey.PublicFromPrivate(key), maxVersion == "*" ? "0.0.0" : maxVersion + ".0", today);
        if (!check.Ok) throw new InvalidOperationException("Новият ключ не мина проверката: " + check.Status);

        if (!File.Exists(RegistryPath)) File.WriteAllText(RegistryPath, "дата;номер;на кого;валиден до;до версия;ключ" + Environment.NewLine, new UTF8Encoding(true));
        File.AppendAllText(RegistryPath, $"{today:yyyy-MM-dd};{id};{info.Licensee.Replace(';', ',')};{exp?.ToString("yyyy-MM-dd") ?? "безсрочно"};{maxVersion};{lic}{Environment.NewLine}");

        Console.WriteLine();
        Console.WriteLine($"Лиценз {id} за „{info.Licensee}“ — " + (exp is { } e ? $"до {e:dd.MM.yyyy}" : "безсрочно") + (maxVersion == "*" ? ", всички версии" : $", до версия {maxVersion}"));
        Console.WriteLine();
        Console.WriteLine(lic);
        Console.WriteLine();
        Console.WriteLine("Клиентът го въвежда в RadoCAD: Помощ → За програмата → „Въведи лицензионен ключ“.");
        Console.WriteLine($"Записан в регистъра: {RegistryPath}");
        return 0;
    }

    static int Verify(string? lic, string? version)
    {
        using var key = LoadPrivate();
        var today = DateOnly.FromDateTime(DateTime.Today);
        var r = LicenseKey.Verify(lic, LicenseKey.PublicFromPrivate(key), version ?? "0.0.0", today);
        Console.WriteLine(r.Status switch
        {
            LicenseStatus.Valid or LicenseStatus.Expired or LicenseStatus.VersionNotCovered =>
                $"{r.Status}: {r.Info!.Licensee}, номер {r.Info.Id}, издаден {r.Info.Issued:dd.MM.yyyy}, " +
                (r.Info.Expires is { } e ? $"до {e:dd.MM.yyyy}" : "безсрочно") + $", версии: {r.Info.MaxVersion}",
            LicenseStatus.Missing => "Не е въведен ключ.",
            _ => "Невалиден — не е подписан с този частен ключ или е повреден.",
        });
        return r.Ok ? 0 : 3;
    }
}
