namespace RadoCAD.Model;

/// <summary>
/// Адресът за дистанционно активиране (Supabase) и публичният му ключ (sb_publishable_… или стария anon).
/// Публичният ключ е публичен по замисъл — с него се викат само двете функции за заявка и проверка; таблицата е затворена.
/// Попълват се от генератора на автора (Настройки → „Запиши в RadoCAD“). Празно = без онлайн активиране.
/// Секретният ключ (sb_secret_… / service_role) НИКОГА не е тук — той е само в генератора.
/// </summary>
public static class ActivationConfig
{
    public const string Url = "https://vuyyjzvrdgdsehorbxsc.supabase.co";
    public const string AnonKey = "sb_publishable_kbbyZSOy5CONszfoIADVyQ_YXAQEuSB";
}
