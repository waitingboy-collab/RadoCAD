namespace RadoCAD.Model;

/// <summary>Голям бутон в лесния режим: знак, надпис, команда (както от командния ред) и подсказка.</summary>
public sealed record EasyButton(string Icon, string Text, string Command, string Tip);

/// <summary>
/// Лесен режим (за хора без CAD опит): горната лента показва само няколко големи бутона,
/// сложните и по-рядко ползваните инструменти се скриват. Изборът се пази в настройките.
/// </summary>
public static class EasyMode
{
    public static readonly IReadOnlyList<EasyButton> Buttons = new[]
    {
        new EasyButton("▣", "Кутия", "BOX", "BOX — кутия по ширина, дълбочина и височина"),
        new EasyButton("▦", "Плоча с отвори", "PLATE", "PLATE — плоча с размери, брой отвори и отстояние; 2D и/или 3D"),
        new EasyButton("★", "Шаблони", "TEMPLATE", "TEMPLATE — корпус с капак, Г-скоба, фланец, профил, вал, втулка, ребро по размери"),
        new EasyButton("⇕", "Издърпай", "PUSH", "PUSH — щракнете плоска стена и я влачете: навън добавя, навътре изрязва; число + Enter = точно"),
        new EasyButton("◎", "Отвор", "HOLE", "HOLE — щракнете стена за центъра на отвора, Enter; M3–M24 по ISO"),
        new EasyButton("◸", "Фаска", "CHAMFER3D", "CHAMFER3D — щракнете ръбовете, Enter; размерът на фаската"),
        new EasyButton("▤", "2D изгледи", "VIEWS", "VIEWS — изгледи отпред, отгоре, отляво и разрез в 2D чертежа"),
        new EasyButton("🖨", "Печат", "PRINT", "PRINT — печат по мащаб с рамка и щампа"),
        new EasyButton("📐", "Размери", "DIMS3D", "DIMS3D — дължина × ширина × височина и диаметрите на отворите върху детайла"),
        new EasyButton("📋", "Карта", "CARD", "CARD — технологична карта за цеха: материал, маса, операции; печат"),
        new EasyButton("🧭", "Стъпка по стъпка", "GUIDE", "GUIDE — водач: какво да натиснете, стъпка по стъпка"),
    };

    public const string Hint =
        "Започнете с „Кутия“ или „Шаблони“ — готов детайл по размери. После „Издърпай“: щракнете стена и я влачете навън (добавя) или навътре (изрязва); " +
        "„Отвор“ и „Фаска“ — с щракване върху стената или ръба. Накрая „2D изгледи“ и „Печат“ или „Карта“ за цеха; не знаете откъде да започнете — „Стъпка по стъпка“. Всичко се отменя с Ctrl+Z.";

    /// <summary>Подсказката се показва в лесен режим, докато не бъде затворена веднъж.</summary>
    public static bool ShowHint(bool easy, bool hintSeen) => easy && !hintSeen;

    /// <summary>Командите на големите бутони (за проверка).</summary>
    public static IEnumerable<string> Commands => Buttons.Select(b => b.Command);
}
