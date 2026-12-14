using System.Security.Cryptography;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.60 — лицензионни ключове: подпис, подправяне, срок, версия, формат.</summary>
public class LicenseTests
{
    static readonly DateOnly Today = new(2026, 12, 14);

    static (ECDsa Key, string Pub) Pair()
    {
        var (pem, pub) = LicenseKey.NewKeyPair();
        var k = ECDsa.Create();
        k.ImportFromPem(pem);
        return (k, pub);
    }

    static LicenseInfo Info(string name = "Моллови 2005 ООД", DateOnly? exp = null, string ver = "0.99")
        => new(name, Today, exp, ver, "20261214-001");

    [Fact]
    public void SignAndVerify_RoundTrip_KeepsAllData()
    {
        var (k, pub) = Pair();
        var lic = LicenseKey.Sign(Info(exp: new DateOnly(2027, 12, 31)), k);
        Assert.StartsWith(LicenseKey.Prefix, lic);
        var r = LicenseKey.Verify(lic, pub, "0.60.0", Today);
        Assert.Equal(LicenseStatus.Valid, r.Status);
        Assert.Equal("Моллови 2005 ООД", r.Info!.Licensee);
        Assert.Equal(new DateOnly(2027, 12, 31), r.Info.Expires);
        Assert.Equal("0.99", r.Info.MaxVersion);
        Assert.Equal("20261214-001", r.Info.Id);
        Assert.Contains("Моллови", r.Text);
    }

    [Fact]
    public void Verify_ToleratesLowercaseSpacesAndLookalikes()
    {
        var (k, pub) = Pair();
        var lic = LicenseKey.Sign(Info(), k);
        var messy = "  " + lic.ToLowerInvariant().Replace("-", " - ") + "\n";
        Assert.True(LicenseKey.Verify(messy, pub, "0.60.0", Today).Ok);
        // O вместо 0 и I/L вместо 1 се приемат (Crockford)
        var body = lic[LicenseKey.Prefix.Length..].Replace('0', 'O').Replace('1', 'I');
        Assert.True(LicenseKey.Verify(LicenseKey.Prefix + body, pub, "0.60.0", Today).Ok);
    }

    [Fact]
    public void TamperedKey_IsInvalid()
    {
        var (k, pub) = Pair();
        var lic = LicenseKey.Sign(Info(), k);
        // сменен един знак някъде в средата
        int i = lic.Length / 2;
        while (lic[i] == '-') i++;
        char c = lic[i] == 'A' ? 'B' : 'A';
        var bad = lic[..i] + c + lic[(i + 1)..];
        Assert.Equal(LicenseStatus.Invalid, LicenseKey.Verify(bad, pub, "0.60.0", Today).Status);
        // отрязан
        Assert.Equal(LicenseStatus.Invalid, LicenseKey.Verify(lic[..^6], pub, "0.60.0", Today).Status);
    }

    [Fact]
    public void ForgedKey_WithAnotherPrivateKey_IsInvalid()
    {
        var (_, pub) = Pair();
        var (other, _) = Pair();
        var forged = LicenseKey.Sign(Info(name: "Някой друг"), other);
        Assert.Equal(LicenseStatus.Invalid, LicenseKey.Verify(forged, pub, "0.60.0", Today).Status);
    }

    [Fact]
    public void Expired_AndLastDayStillValid()
    {
        var (k, pub) = Pair();
        var lic = LicenseKey.Sign(Info(exp: new DateOnly(2026, 12, 31)), k);
        Assert.True(LicenseKey.Verify(lic, pub, "0.60.0", new DateOnly(2026, 12, 31)).Ok);
        var r = LicenseKey.Verify(lic, pub, "0.60.0", new DateOnly(2027, 1, 1));
        Assert.Equal(LicenseStatus.Expired, r.Status);
        Assert.Contains("изтекъл", r.Text);
    }

    [Theory]
    [InlineData("0.99", "0.60.0", true)]
    [InlineData("0.99", "0.99.7", true)]
    [InlineData("0.99", "1.0.0", false)]
    [InlineData("0.65", "0.66.0", false)]
    [InlineData("1.2", "0.99.0", true)]
    [InlineData("*", "7.3.1", true)]
    public void VersionCoverage(string max, string app, bool covered)
    {
        Assert.Equal(covered, LicenseKey.Covers(max, app));
        var (k, pub) = Pair();
        var r = LicenseKey.Verify(LicenseKey.Sign(Info(ver: max), k), pub, app, Today);
        Assert.Equal(covered ? LicenseStatus.Valid : LicenseStatus.VersionNotCovered, r.Status);
    }

    [Fact]
    public void MissingKey_NoPublicKey_Garbage()
    {
        var (_, pub) = Pair();
        Assert.Equal(LicenseStatus.Missing, LicenseKey.Verify(null, pub, "0.60.0", Today).Status);
        Assert.Equal(LicenseStatus.Missing, LicenseKey.Verify("   ", pub, "0.60.0", Today).Status);
        Assert.Equal(LicenseStatus.NoPublicKey, LicenseKey.Verify("RCAD1-ABCDE", "", "0.60.0", Today).Status);
        Assert.Equal(LicenseStatus.Invalid, LicenseKey.Verify("здравей", pub, "0.60.0", Today).Status);
        Assert.Equal(LicenseStatus.Invalid, LicenseKey.Verify("RCAD1-!!!!!", pub, "0.60.0", Today).Status);
        Assert.Equal(LicenseStatus.Invalid, LicenseKey.Verify("RCAD1-ABCDE", "не-е-ключ", "0.60.0", Today).Status);
    }

    [Fact]
    public void Sign_RejectsBadInput_AndCleansSeparators()
    {
        var (k, pub) = Pair();
        Assert.Throws<ArgumentException>(() => LicenseKey.Sign(Info(name: " "), k));
        Assert.Throws<ArgumentException>(() => LicenseKey.Sign(Info(ver: "нова"), k));
        // „|“ в името не може да счупи полетата
        var r = LicenseKey.Verify(LicenseKey.Sign(Info(name: "А|Б ООД"), k), pub, "0.60.0", Today);
        Assert.True(r.Ok);
        Assert.Equal("А/Б ООД", r.Info!.Licensee);
    }

    [Fact]
    public void Base32_RoundTrip()
    {
        var rnd = new Random(7);
        for (int n = 0; n < 50; n++)
        {
            var b = new byte[rnd.Next(0, 200)];
            rnd.NextBytes(b);
            Assert.Equal(b, LicenseKey.FromBase32(LicenseKey.ToBase32(b)));
        }
    }

    [Fact]
    public void Store_SavesAndLoads()
    {
        var path = Path.Combine(Path.GetTempPath(), "radocad-lic-" + Guid.NewGuid().ToString("N"), "license.key");
        Assert.Null(LicenseStore.Load(path));
        LicenseStore.Save("  RCAD1-ABC  ", path);
        Assert.Equal("RCAD1-ABC", LicenseStore.Load(path));
        Directory.Delete(Path.GetDirectoryName(path)!, true);
    }

    [Fact]
    public void Repo_HasNoPrivateKey()
    {
        // частният ключ никога не трябва да е в репото
        var root = T.RepoRoot();
        var pems = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}"))
            .Where(f => f.EndsWith(".pem", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && File.ReadAllText(f).Contains("BEGIN " + "PRIVATE KEY"))
            .ToList();
        Assert.Empty(pems);
        Assert.Contains("*.pem", File.ReadAllText(Path.Combine(root, ".gitignore")));
    }
}
