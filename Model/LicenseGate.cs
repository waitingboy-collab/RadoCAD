namespace RadoCAD.Model;

/// <summary>
/// 0.60 — кое изисква активиран лиценз. Без лиценз програмата отваря, разглежда и чертае, но не записва,
/// не изнася (DXF/STL/STEP), не печата и не дава G-код. Ако в сглобката няма публичен ключ
/// (LicensePublicKey.Spki е празен — напр. сглобка за разработка), нищо не се спира.
/// </summary>
public static class LicenseGate
{
    public static bool Enforced(string publicSpki) => !string.IsNullOrWhiteSpace(publicSpki);

    public static bool Allows(LicenseCheck check, string publicSpki) => !Enforced(publicSpki) || check.Ok;

    public const string Locked = "Без активиране можете да отваряте, разглеждате и чертаете. Записът, износът (DXF, STL, STEP), " +
                                 "печатът и G-кодът работят след активиране.";

    public static string Prompt(LicenseCheck check, string? action) =>
        (action == null ? "RadoCAD не е активиран на този компютър." : $"„{action}“ изисква активиран RadoCAD.") +
        "\n\n" + check.Text + "\n\n" + Locked + "\n\nДа отворя активирането? Там натиснете „Заяви активиране онлайн…“ или „Въведи ключ…“.";
}
