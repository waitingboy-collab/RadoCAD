namespace RadoCAD.Model;

/// <summary>
/// Публичният ключ за проверка на лицензите (SPKI, Base64). Попълва се от генератора на автора
/// (командата init --repo <папката на RadoCAD>). Генераторът не е в репото.
/// Частният ключ НЕ е тук и никога не влиза в репото — той е само на компютъра на автора.
/// Празно = проверката на лицензи още не е настроена.
/// </summary>
public static class LicensePublicKey
{
    public const string Spki = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEUsTgm69DTXAItnJH4IhR/pt/RY7RehcEZnURQcChXRhL7lgxadVTEvxO4WSI4IPQOCjroY5yz39DgZJWUBGDaA==";
}
