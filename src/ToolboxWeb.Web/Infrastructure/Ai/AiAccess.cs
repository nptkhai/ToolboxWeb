using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using ToolboxWeb.Web.Infrastructure.Hosting;

namespace ToolboxWeb.Web.Infrastructure.Ai;

/// <summary>
/// Where AI exists: the desktop only for now (docs/AI_PLAN.md). The IIS site comes with stage 5 and
/// its own list of allowed accounts; the web copy, which stores nothing, never has it.
/// </summary>
public sealed class AiAccess(AppModeInfo mode)
{
    public bool IsAllowed => mode.IsDesktop;

    /// <summary>Agent CLIs and reading source folders belong to the person at this computer: they stay desktop only after stage 5 too.</summary>
    public bool IsCliAllowed => mode.IsDesktop;
}

/// <summary>Answers 404 when <see cref="AiAccess"/> denies.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AiAccessRequiredAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (!context.HttpContext.RequestServices.GetRequiredService<AiAccess>().IsAllowed)
        {
            context.Result = new NotFoundResult();
        }
    }
}
