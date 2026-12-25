using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Localization;
using ToolboxWeb.Web.Constants;
using Microsoft.Extensions.Options;
using ToolboxWeb.Web.Domain;
using ToolboxWeb.Web.Infrastructure.Hosting;
using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Areas.Identity.Pages.Account;

[AllowAnonymous]
public class LoginModel : PageModel
{
    private const string LocalMode = "local";
    private const string JiraMode = "jira";
    private const string RegisterMode = "register";

    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IStringLocalizer<SharedResource> _localizer;
    private readonly IJiraAuthService _jiraAuth;
    private readonly IOptions<JiraOptions> _jiraOptions;
    private readonly AppModeInfo _mode;
    private readonly ILogger<LoginModel> _logger;

    public LoginModel(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        IStringLocalizer<SharedResource> localizer,
        IJiraAuthService jiraAuth,
        IOptions<JiraOptions> jiraOptions,
        AppModeInfo mode,
        ILogger<LoginModel> logger)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _localizer = localizer;
        _jiraAuth = jiraAuth;
        _jiraOptions = jiraOptions;
        _mode = mode;
        _logger = logger;
    }

    [BindProperty]
    public LocalLoginInputModel LocalInput { get; set; } = new();

    [BindProperty]
    public JiraLoginInputModel JiraInput { get; set; } = new();

    // Bound by OnPostRegisterAsync only, so a failed sign-in does not mark the register fields as missing.
    public RegisterInputModel RegisterInput { get; private set; } = new();

    public string ReturnUrl { get; private set; } = string.Empty;
    public string? LocalErrorMessage { get; private set; }
    public string? JiraErrorMessage { get; private set; }
    public string ActiveMode { get; private set; } = JiraMode;

    public class RegisterInputModel
    {
        [Required(ErrorMessage = "Account.Validation.Required")]
        [EmailAddress(ErrorMessage = "Account.Validation.Email")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Account.Validation.Required")]
        [StringLength(100, MinimumLength = 6, ErrorMessage = "Account.Validation.PasswordLength")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Compare(nameof(Password), ErrorMessage = "Account.Validation.PasswordMismatch")]
        public string? ConfirmPassword { get; set; }
    }

    // Opens on the Jira panel; mode=local opens the Toolkit one (the way back from pages only Toolkit accounts use),
    // mode=register the register form (the old Register address and the header button).
    public IActionResult OnGet(string? returnUrl = null, string? mode = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            var isJiraUser = User.HasClaim(ToolboxClaimTypes.AuthSource, AuthSources.Jira);
            return LocalRedirect(ResolveReturnUrl(returnUrl, isJiraUser));
        }

        ReturnUrl = NormalizeReturnUrl(returnUrl);
        JiraInput.BaseUrl = _jiraOptions.Value.DefaultBaseUrl;
        ActiveMode = _mode.IsWeb ? JiraMode : mode?.ToLowerInvariant() switch
        {
            LocalMode => LocalMode,
            RegisterMode => RegisterMode,
            _ => JiraMode
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        // The web copy has no Toolkit accounts: Jira sign-in only (OnPostJiraAsync).
        if (_mode.IsWeb)
        {
            return NotFound();
        }

        ReturnUrl = NormalizeReturnUrl(returnUrl);
        JiraInput.BaseUrl = _jiraOptions.Value.DefaultBaseUrl;
        ActiveMode = LocalMode;

        if (string.IsNullOrWhiteSpace(LocalInput.Email) || string.IsNullOrWhiteSpace(LocalInput.Password))
        {
            LocalErrorMessage = _localizer["Login.Local.Required"].Value;
            return Page();
        }

        var result = await _signInManager.PasswordSignInAsync(LocalInput.Email.Trim(), LocalInput.Password, LocalInput.RememberMe, lockoutOnFailure: false);
        if (result.Succeeded)
        {
            return LocalRedirect(ResolveReturnUrl(returnUrl, isJiraUser: false));
        }

        // Accounts with two-factor authentication continue with a code from the authenticator app.
        if (result.RequiresTwoFactor)
        {
            return RedirectToPage("./LoginWith2fa", new { returnUrl, rememberMe = LocalInput.RememberMe });
        }

        if (result.IsLockedOut)
        {
            LocalErrorMessage = _localizer["Login.Local.LockedOut"].Value;
            return Page();
        }

        LocalErrorMessage = _localizer["Login.Local.Failed"].Value;
        return Page();
    }

    public async Task<IActionResult> OnPostJiraAsync(string? returnUrl = null)
    {
        ReturnUrl = NormalizeReturnUrl(returnUrl);
        ActiveMode = JiraMode;

        if (string.IsNullOrWhiteSpace(JiraInput.BaseUrl)
            || string.IsNullOrWhiteSpace(JiraInput.Username)
            || string.IsNullOrWhiteSpace(JiraInput.Password))
        {
            JiraErrorMessage = _localizer["Login.Jira.Required"].Value;
            return Page();
        }

        var result = await _jiraAuth.SignInAsync(HttpContext, JiraInput.BaseUrl, JiraInput.Username, JiraInput.Password);
        if (result.Succeeded)
        {
            return LocalRedirect(ResolveReturnUrl(returnUrl, isJiraUser: true));
        }

        JiraErrorMessage = string.IsNullOrWhiteSpace(result.Message) ? _localizer["Jira.LoginFailed"].Value : result.Message;
        return Page();
    }

    /// <summary>
    /// New Toolkit account with email and password. Accounts are usable at once
    /// (RequireConfirmedAccount is off and no email sender is configured).
    /// </summary>
    public async Task<IActionResult> OnPostRegisterAsync([Bind(Prefix = nameof(RegisterInput))] RegisterInputModel registerInput, string? returnUrl = null)
    {
        if (_mode.IsWeb)
        {
            return NotFound();
        }

        ReturnUrl = NormalizeReturnUrl(returnUrl);
        JiraInput.BaseUrl = _jiraOptions.Value.DefaultBaseUrl;
        ActiveMode = RegisterMode;
        RegisterInput = registerInput;

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var email = registerInput.Email.Trim();
        var user = new ApplicationUser { UserName = email, Email = email };
        var result = await _userManager.CreateAsync(user, registerInput.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(string.Empty, error.Description);
            }

            return Page();
        }

        _logger.LogInformation("A user created a new account with a password.");
        await _signInManager.SignInAsync(user, isPersistent: false);
        return LocalRedirect(ResolveReturnUrl(returnUrl, isJiraUser: false));
    }

    private string ResolveReturnUrl(string? returnUrl, bool isJiraUser = false)
    {
        var normalizedReturnUrl = NormalizeReturnUrl(returnUrl);
        if (!string.IsNullOrWhiteSpace(normalizedReturnUrl))
        {
            if (isJiraUser || !IsJiraOnlyPath(normalizedReturnUrl))
            {
                return normalizedReturnUrl;
            }
        }

        return isJiraUser
            ? (Url.RouteUrl(ToolboxRouteSlugs.RouteNames.JiraHomeHtml) ?? "/requests.html")
            : (Url.RouteUrl(ToolboxRouteSlugs.RouteNames.DashboardHtml) ?? "/dashboard.html");
    }

    private string NormalizeReturnUrl(string? returnUrl)
    {
        return Url.IsLocalUrl(returnUrl) ? returnUrl! : string.Empty;
    }

    private static bool IsJiraOnlyPath(string returnUrl) => ToolboxRouteSlugs.IsJiraScreen(returnUrl);
}
