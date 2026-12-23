namespace Studify.Data;

/// <summary>
/// Предмет: верхний уровень обучения. Внутри предмета находятся темы (<see cref="Post"/>),
/// ролики и задания. У каждого предмета есть преподаватель-владелец.
/// </summary>
public class Section
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>Имя иконки из <c>Icon.razor</c>; пустое — предмет без иконки.</summary>
    public string? Icon { get; set; }

    /// <summary>Порядок вывода. Первый предмет — 1.</summary>
    public int SortOrder { get; set; }

    /// <summary>Преподаватель-владелец предмета.</summary>
    public string OwnerId { get; set; } = string.Empty;

    public ApplicationUser Owner { get; set; } = null!;

    /// <summary>
    /// true — предмет видят все группы; false — только группы из <see cref="GroupVisibility"/>.
    /// </summary>
    public bool VisibleToAllGroups { get; set; } = true;

    /// <summary>Группы, которым виден предмет, когда VisibleToAllGroups = false.</summary>
    public ICollection<SectionGroup> GroupVisibility { get; set; } = [];

    public ICollection<Post> Posts { get; set; } = [];

    public ICollection<Video> Videos { get; set; } = [];
}
