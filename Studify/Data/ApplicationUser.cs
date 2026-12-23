using Microsoft.AspNetCore.Identity;

namespace Studify.Data;

// Add profile data for application users by adding properties to the ApplicationUser class
public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = string.Empty;
    public bool IsPrimaryAdmin { get; set; }
    public int? GroupId { get; set; }
    public Group? Group { get; set; }
}
