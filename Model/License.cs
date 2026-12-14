using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace RadoCAD.Model;

/// <summary>Данните в един лицензионен ключ.</summary>
/// <param name="Licensee">На кого е лицензът (фирма или човек).</param>
/// <param name="Issued">Дата на издаване.</param>
/// <param name="Expires">До коя дата важи (включително); null = безсрочно.</param>
/// <param name="MaxVersion">До коя версия важи, „0.99“ (главна.второстепенна); „*“ = всички.</param>
/// <param name="Id">Номер на лиценза — за твоя регистър.</param>
/// <param name="Machine">Компютърът, за който е ключът (16 шестнадесетични знака); празно = за всеки компютър.</param>
public sealed record LicenseInfo(string Licensee, DateOnly Issued, DateOnly? Expires, string MaxVersion, string Id, string Machine = "");

public enum LicenseStatus
{
    /// <summary>Ключът е истински и важи за тази версия и дата.</summary>
    Valid,
    /// <summary>Няма въведен ключ.</summary>
    Missing,
    /// <summary>Ключът е повреден, сменен или не е подписан от автора.</summary>
    Invalid,
    /// <summary>Истински, но срокът е изтекъл.</summary>
    Expired,
    /// <summary>Истински, но не покрива тази версия на програмата.</summary>
    VersionNotCovered,
    /// <summary>В програмата още няма публичен ключ (генераторът не е настроен).</summary>
    NoPublicKey,
    /// <summary>Истински, но е издаден за друг компютър.</summary>
    WrongMachine,
    /// <summary>Лицензът е отнет от автора (при онлайн проверка).</summary>
    Revoked,
}

public sealed record LicenseCheck(LicenseStatus Status, LicenseInfo? Info)
{
    public bool Ok => Status == LicenseStatus.Valid;

    public string Text => Status switch
    {
        LicenseStatus.Valid => $"Лицензирано на: {Info!.Licensee}" +
                               (Info.MaxVersion == "*" ? "" : $" · до версия {Info.MaxVersion}") +
                               (Info.Expires is { } e ? $" · валидно до {e:dd.MM.yyyy}" : " · безсрочно"),
        LicenseStatus.Missing => "Без лиценз — въведете лицензионния ключ, който сте получили.",
        LicenseStatus.Expired => $"Лицензът на {Info!.Licensee} е изтекъл на {Info.Expires:dd.MM.yyyy}.",
        LicenseStatus.VersionNotCovered => $"Лицензът на {Info!.Licensee} важи до версия {Info.MaxVersion}, а тази е {AppInfo.Version}.",
        LicenseStatus.NoPublicKey => "Проверката на лицензи още не е настроена в тази версия.",
        LicenseStatus.WrongMachine => $"Ключът на {Info!.Licensee} е за друг компютър — заявете активиране за този.",
        LicenseStatus.Revoked => "Лицензът е отнет. За подробности се свържете с автора.",
        _ => "Ключът не е валиден — проверете дали е копиран изцяло.",
    };
}

/// <summary>
/// Етап 0.60 — лицензионни ключове, които се проверяват без интернет.
/// Ключът съдържа данните (на кого, до кога, до коя версия) и подпис ECDSA P-256 / SHA-256.
/// Подписва се с частния ключ, който е само на компютъра на автора (генераторът също не е в репото);
/// програмата има само публичния ключ (LicensePublicKey.Spki) — с него може да провери ключ, но не и да направи нов.
/// Формат: „RCAD1-“ + Base32 (Crockford) на [2 байта дължина][данни UTF-8][64 байта подпис], на групи по 5 знака.
/// </summary>
public static class LicenseKey
{
    public const string Prefix = "RCAD1-";
    const int SigLen = 64;
    const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    // ---------- данни ----------

    static string Clean(string s) => s.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ').Trim();

    /// <summary>
    /// Текстът, който се подписва: „1|на кого|издаден|валиден до (или 0)|до версия|номер“,
    /// а с компютър — „2|…|номер|компютър“.
    /// </summary>
    public static string Payload(LicenseInfo i)
    {
        var fields = new List<string> { string.IsNullOrEmpty(i.Machine) ? "1" : "2", Clean(i.Licensee), i.Issued.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            i.Expires?.ToString("yyyyMMdd", CultureInfo.InvariantCulture) ?? "0", Clean(i.MaxVersion), Clean(i.Id) };
        if (!string.IsNullOrEmpty(i.Machine)) fields.Add(Clean(i.Machine).ToLowerInvariant());
        return string.Join('|', fields);
    }

    static LicenseInfo? Parse(string payload)
    {
        var p = payload.Split('|');
        if (!(p.Length == 6 && p[0] == "1" || p.Length == 7 && p[0] == "2") || p[1].Length == 0) return null;
        if (p.Length == 7 && !IsMachine(p[6])) return null;
        if (!DateOnly.TryParseExact(p[2], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var issued)) return null;
        DateOnly? exp = null;
        if (p[3] != "0")
        {
            if (!DateOnly.TryParseExact(p[3], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var e)) return null;
            exp = e;
        }
        if (p[4] != "*" && ParseVersion(p[4]) == null) return null;
        return new LicenseInfo(p[1], issued, exp, p[4], p[5], p.Length == 7 ? p[6] : "");
    }

    /// <summary>Идентификатор на компютър: 16 шестнадесетични знака (малки букви).</summary>
    public static bool IsMachine(string m) => m.Length == 16 && m.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    // ---------- подписване (само генераторът) ----------

    /// <summary>Нов ключ, подписан с частния ключ на автора.</summary>
    public static string Sign(LicenseInfo info, ECDsa privateKey)
    {
        if (string.IsNullOrWhiteSpace(info.Licensee)) throw new ArgumentException("Липсва на кого е лицензът.");
        if (info.MaxVersion != "*" && ParseVersion(info.MaxVersion) == null) throw new ArgumentException("Версията е във вида 0.99 или *.");
        if (!string.IsNullOrEmpty(info.Machine) && !IsMachine(info.Machine.ToLowerInvariant())) throw new ArgumentException("Компютърът е 16 шестнадесетични знака.");
        var data = Encoding.UTF8.GetBytes(Payload(info));
        if (data.Length > 1000) throw new ArgumentException("Името е твърде дълго.");
        var sig = privateKey.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var all = new byte[2 + data.Length + sig.Length];
        all[0] = (byte)(data.Length >> 8);
        all[1] = (byte)data.Length;
        data.CopyTo(all, 2);
        sig.CopyTo(all, 2 + data.Length);
        var b32 = ToBase32(all);
        var groups = Enumerable.Range(0, (b32.Length + 4) / 5).Select(k => b32.Substring(k * 5, Math.Min(5, b32.Length - k * 5)));
        return Prefix + string.Join('-', groups);
    }

    /// <summary>Нова двойка ключове. Връща частния (PKCS#8 PEM — пази се само при автора) и публичния (SPKI, Base64 — влиза в програмата).</summary>
    public static (string PrivatePem, string PublicSpki) NewKeyPair()
    {
        using var k = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (k.ExportPkcs8PrivateKeyPem(), Convert.ToBase64String(k.ExportSubjectPublicKeyInfo()));
    }

    public static string PublicFromPrivate(ECDsa privateKey) => Convert.ToBase64String(privateKey.ExportSubjectPublicKeyInfo());

    // ---------- проверка (програмата) ----------

    /// <summary>Проверява ключа с публичния ключ; после срока, версията и (ако е обвързан) компютъра.</summary>
    public static LicenseCheck Verify(string? key, string publicSpki, string appVersion, DateOnly today, string? machine = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return new(LicenseStatus.Missing, null);
        if (string.IsNullOrWhiteSpace(publicSpki)) return new(LicenseStatus.NoPublicKey, null);
        var s = new string(key.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (!s.StartsWith(Prefix)) return new(LicenseStatus.Invalid, null);
        var bytes = FromBase32(s[Prefix.Length..].Replace("-", ""));
        if (bytes == null || bytes.Length < 2 + SigLen) return new(LicenseStatus.Invalid, null);
        int len = (bytes[0] << 8) | bytes[1];
        if (bytes.Length != 2 + len + SigLen) return new(LicenseStatus.Invalid, null);
        var data = bytes.AsSpan(2, len).ToArray();
        var sig = bytes.AsSpan(2 + len, SigLen).ToArray();
        try
        {
            using var pub = ECDsa.Create();
            pub.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicSpki), out _);
            if (!pub.VerifyData(data, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
                return new(LicenseStatus.Invalid, null);
        }
        catch (Exception) { return new(LicenseStatus.Invalid, null); }

        string text;
        try { text = new UTF8Encoding(false, true).GetString(data); }
        catch (Exception) { return new(LicenseStatus.Invalid, null); }
        if (Parse(text) is not { } info) return new(LicenseStatus.Invalid, null);
        if (info.Machine.Length > 0 && !string.Equals(info.Machine, machine, StringComparison.OrdinalIgnoreCase))
            return new(LicenseStatus.WrongMachine, info);
        if (info.Expires is { } e && today > e) return new(LicenseStatus.Expired, info);
        if (!Covers(info.MaxVersion, appVersion)) return new(LicenseStatus.VersionNotCovered, info);
        return new(LicenseStatus.Valid, info);
    }

    /// <summary>„0.99“ покрива всички 0.x до 0.99 включително; „*“ — всичко.</summary>
    public static bool Covers(string maxVersion, string appVersion)
    {
        if (maxVersion == "*") return true;
        if (ParseVersion(maxVersion) is not { } max || ParseVersion(appVersion) is not { } app) return false;
        return app.Major < max.Major || app.Major == max.Major && app.Minor <= max.Minor;
    }

    static (int Major, int Minor)? ParseVersion(string v)
    {
        var p = v.Trim().TrimStart('v', 'V').Split('.', '-', '+');
        if (p.Length < 2 || !int.TryParse(p[0], out int a) || !int.TryParse(p[1], out int b) || a < 0 || b < 0) return null;
        return (a, b);
    }

    // ---------- Base32 (Crockford, без O/I/L/U — по-трудно се бъркат при преписване) ----------

    public static string ToBase32(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[]? FromBase32(string s)
    {
        var res = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var raw in s)
        {
            char c = raw switch { 'O' => '0', 'I' or 'L' => '1', _ => raw };
            int v = Alphabet.IndexOf(c);
            if (v < 0) return null;
            buffer = (buffer << 5) | v;
            bits += 5;
            if (bits >= 8) { res.Add((byte)((buffer >> (bits - 8)) & 0xFF)); bits -= 8; }
        }
        return res.ToArray();
    }
}

/// <summary>Къде програмата пази въведения ключ: %AppData%\RadoCAD\license.key.</summary>
public static class LicenseStore
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RadoCAD");
    public static string DefaultPath => Path.Combine(Dir, "license.key");
    static string RevokedPath(string keyPath) => Path.Combine(Path.GetDirectoryName(keyPath)!, "license.revoked");

    /// <summary>Идентификаторът на този компютър (задава се от програмата при стартиране; в тестовете — ръчно).</summary>
    public static string? Machine { get; set; }

    /// <summary>Отбелязва лиценза като отнет (след онлайн проверка) или маха отметката.</summary>
    public static void SetRevoked(bool revoked, string? path = null)
    {
        var p = RevokedPath(path ?? DefaultPath);
        try
        {
            if (revoked) { Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, DateTime.UtcNow.ToString("o")); }
            else if (File.Exists(p)) File.Delete(p);
        }
        catch (Exception) { }
    }

    public static bool IsRevoked(string? path = null) => File.Exists(RevokedPath(path ?? DefaultPath));

    public static string? Load(string? path = null)
    {
        try { var p = path ?? DefaultPath; return File.Exists(p) ? File.ReadAllText(p).Trim() : null; }
        catch (Exception) { return null; }
    }

    public static void Save(string key, string? path = null)
    {
        var p = path ?? DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, key.Trim());
        SetRevoked(false, p);
    }

    /// <summary>Състоянието на лиценза на този компютър за текущата версия.</summary>
    public static LicenseCheck Current(string? path = null) => Check(Load(path), IsRevoked(path), LicensePublicKey.Spki, AppInfo.Version, DateOnly.FromDateTime(DateTime.Today), Machine);

    public static LicenseCheck Check(string? key, bool revoked, string publicSpki, string appVersion, DateOnly today, string? machine)
    {
        var c = LicenseKey.Verify(key, publicSpki, appVersion, today, machine);
        return revoked && c.Info != null ? c with { Status = LicenseStatus.Revoked } : c;
    }
}
