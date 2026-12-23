namespace Studify.Data;

/// <summary>
/// Видимость предмета для конкретной учебной группы. Используется, когда
/// <see cref="Section.VisibleToAllGroups"/> = false.
/// </summary>
public class SectionGroup
{
    public int SectionId { get; set; }
    public Section? Section { get; set; }

    public int GroupId { get; set; }
    public Group? Group { get; set; }
}
