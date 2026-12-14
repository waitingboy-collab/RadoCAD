namespace RadoCAD.Model;

/// <summary>
/// Адресът за дистанционно активиране (Supabase) и публичният му anon ключ. Anon ключът е публичен по
/// замисъл — с него се викат само двете функции за заявка и проверка; таблицата е затворена.
/// Попълват се от генератора на автора (Настройки → „Запиши в RadoCAD“). Празно = без онлайн активиране.
/// service_role ключът НИКОГА не е тук — той е само в генератора.
/// </summary>
public static class ActivationConfig
{
    public const string Url = "";
    public const string AnonKey = "";
}
