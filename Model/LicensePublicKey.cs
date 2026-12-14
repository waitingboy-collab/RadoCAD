namespace RadoCAD.Model;

/// <summary>
/// Публичният ключ за проверка на лицензите (SPKI, Base64). Попълва се автоматично от генератора:
///   dotnet run --project Tools/RadoCAD.KeyGen -- init --repo .
/// Частният ключ НЕ е тук и никога не влиза в репото — той е само на компютъра на автора.
/// Празно = проверката на лицензи още не е настроена.
/// </summary>
public static class LicensePublicKey
{
    public const string Spki = "";
}
