using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ToolboxWeb.Web.Areas.Identity.Pages.Account;

/// <summary>
/// The register form sits on the sign-in card (<see cref="LoginModel.OnPostRegisterAsync"/>). This page
/// keeps the old address working, and keeps the Identity package's own Register page from showing there.
/// </summary>
[AllowAnonymous]
public class RegisterModel : PageModel
{
    public IActionResult OnGet(string? returnUrl = null) => RedirectToPage("./Login", new { mode = "register", returnUrl });

    // A form left open from before the change.
    public IActionResult OnPost(string? returnUrl = null) => OnGet(returnUrl);
}
