namespace Studify.Components.Shared;

/// <summary>Категория иконок предмета для визуального выбора.</summary>
public sealed record IconCategory(string Title, string[] Icons);

/// <summary>Набор иконок, которые можно выбрать для предмета, с группировкой по темам.</summary>
public static class SectionIcons
{
    public const string Fallback = "grid";

    public static readonly IconCategory[] Categories =
    [
        new("Общие", ["grid", "book", "cap", "post", "tasks", "video", "calendar", "clock", "users", "award", "sparkles", "home", "help", "shield", "flame", "chart", "pen"]),
        new("Точные и естественные науки", ["calculator", "sigma", "function", "ruler", "compass", "atom", "flask", "microscope", "dna", "leaf", "telescope", "globe", "wave", "magnet", "thermometer", "planet"]),
        new("Языки и гуманитарные", ["book-open", "languages", "landmark", "scale", "scroll", "feather", "brain", "heart-hand", "coins", "banknote", "map", "society"]),
        new("Техника и IT", ["monitor", "code", "terminal", "cpu", "circuit", "robot", "database", "network", "gear", "wrench", "building", "blueprint", "car", "plane", "hammer"]),
        new("Творчество и спорт", ["palette", "music", "theater", "film", "camera", "brush", "dance", "dumbbell", "ball", "chess", "chef", "tourism", "first-aid", "safety"])
    ];

    public static readonly string[] All = Categories.SelectMany(category => category.Icons).ToArray();

    private static readonly Dictionary<string, string> Labels = new()
    {
        ["grid"] = "Сетка",
        ["book"] = "Книга",
        ["cap"] = "Учёба",
        ["post"] = "Тема",
        ["tasks"] = "Задания",
        ["video"] = "Видео",
        ["calendar"] = "Календарь",
        ["clock"] = "Время",
        ["users"] = "Люди",
        ["award"] = "Награда",
        ["sparkles"] = "Искры",
        ["home"] = "Главная",
        ["help"] = "Помощь",
        ["shield"] = "Щит",
        ["flame"] = "Огонь",
        ["chart"] = "График",
        ["pen"] = "Перо",
        ["calculator"] = "Калькулятор",
        ["sigma"] = "Сумма",
        ["function"] = "Функция",
        ["ruler"] = "Линейка",
        ["compass"] = "Циркуль",
        ["atom"] = "Атом",
        ["flask"] = "Лаборатория",
        ["microscope"] = "Микроскоп",
        ["dna"] = "ДНК",
        ["leaf"] = "Растение",
        ["telescope"] = "Телескоп",
        ["globe"] = "Глобус",
        ["wave"] = "Волна",
        ["magnet"] = "Магнит",
        ["thermometer"] = "Термометр",
        ["planet"] = "Планета",
        ["book-open"] = "Открытая книга",
        ["languages"] = "Языки",
        ["landmark"] = "Памятник",
        ["scale"] = "Весы",
        ["scroll"] = "Свиток",
        ["feather"] = "Перо для письма",
        ["brain"] = "Мозг",
        ["heart-hand"] = "Забота",
        ["coins"] = "Монеты",
        ["banknote"] = "Банкнота",
        ["map"] = "Карта",
        ["society"] = "Общество",
        ["monitor"] = "Монитор",
        ["code"] = "Код",
        ["terminal"] = "Терминал",
        ["cpu"] = "Процессор",
        ["circuit"] = "Схема",
        ["robot"] = "Робот",
        ["database"] = "База данных",
        ["network"] = "Сеть",
        ["gear"] = "Шестерёнка",
        ["wrench"] = "Ключ",
        ["building"] = "Здание",
        ["blueprint"] = "Чертёж",
        ["car"] = "Автомобиль",
        ["plane"] = "Самолёт",
        ["hammer"] = "Молоток",
        ["palette"] = "Палитра",
        ["music"] = "Музыка",
        ["theater"] = "Театр",
        ["film"] = "Кино",
        ["camera"] = "Фотоаппарат",
        ["brush"] = "Кисть",
        ["dance"] = "Танец",
        ["dumbbell"] = "Спортзал",
        ["ball"] = "Мяч",
        ["chess"] = "Шахматы",
        ["chef"] = "Кулинария",
        ["tourism"] = "Туризм",
        ["first-aid"] = "Первая помощь",
        ["safety"] = "Безопасность"
    };

    /// <summary>Русское название иконки для подсказок.</summary>
    public static string Label(string icon) => Labels.TryGetValue(icon, out var label) ? label : icon;

    /// <summary>Возвращает сохранённую иконку или стандартную, если она пустая либо неизвестна.</summary>
    public static string Resolve(string? icon) =>
        !string.IsNullOrWhiteSpace(icon) && All.Contains(icon) ? icon : Fallback;
}
