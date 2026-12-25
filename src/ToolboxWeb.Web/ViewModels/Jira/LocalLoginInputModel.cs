namespace ToolboxWeb.Web.ViewModels.Jira;

public sealed class LocalLoginInputModel
{
    public string? Email { get; set; }
    public string? Password { get; set; }
    public bool RememberMe { get; set; }
}
