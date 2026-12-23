namespace Studify.Data;

public class Group
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public ICollection<ApplicationUser> Users { get; set; } = [];
    public ICollection<TaskGroup> TaskGroups { get; set; } = [];
    public ICollection<SectionGroup> SectionGroups { get; set; } = [];
}
