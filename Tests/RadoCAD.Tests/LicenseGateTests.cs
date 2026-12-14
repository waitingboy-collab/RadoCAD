using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.60 — кога програмата спира запис/износ/печат/G-код.</summary>
public class LicenseGateTests
{
    static readonly LicenseInfo Info = new("Фирма", new DateOnly(2026, 12, 14), null, "*", "1");

    [Fact]
    public void NoPublicKey_NothingLocked()
    {
        Assert.False(LicenseGate.Enforced(""));
        Assert.True(LicenseGate.Allows(new LicenseCheck(LicenseStatus.Missing, null), ""));
        Assert.True(LicenseGate.Allows(new LicenseCheck(LicenseStatus.NoPublicKey, null), "  "));
    }

    [Theory]
    [InlineData(LicenseStatus.Missing)]
    [InlineData(LicenseStatus.Invalid)]
    [InlineData(LicenseStatus.Expired)]
    [InlineData(LicenseStatus.VersionNotCovered)]
    [InlineData(LicenseStatus.WrongMachine)]
    [InlineData(LicenseStatus.Revoked)]
    public void WithPublicKey_OnlyValidAllows(LicenseStatus status)
    {
        Assert.True(LicenseGate.Enforced("MFkw"));
        Assert.False(LicenseGate.Allows(new LicenseCheck(status, status == LicenseStatus.Missing ? null : Info), "MFkw"));
        Assert.True(LicenseGate.Allows(new LicenseCheck(LicenseStatus.Valid, Info), "MFkw"));
    }

    [Fact]
    public void Prompt_NamesActionAndWhatStillWorks()
    {
        var p = LicenseGate.Prompt(new LicenseCheck(LicenseStatus.Missing, null), "Експорт DXF");
        Assert.Contains("„Експорт DXF“ изисква активиран RadoCAD", p);
        Assert.Contains("разглеждате и чертаете", p);
        Assert.Contains("Заяви активиране онлайн", p);
        Assert.StartsWith("RadoCAD не е активиран", LicenseGate.Prompt(new LicenseCheck(LicenseStatus.Missing, null), null));
    }
}
