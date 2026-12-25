using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Models;

namespace ToolboxWeb.Web.Controllers;

public class HomeController : Controller
{
    public IActionResult Index()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            var jiraHomeHref = Url.RouteUrl(ToolboxRouteSlugs.RouteNames.JiraHomeHtml) ?? "/requests.html";
            var dashboardHref = Url.RouteUrl(ToolboxRouteSlugs.RouteNames.DashboardHtml) ?? "/dashboard.html";
            var isJiraUser = User.HasClaim(ToolboxClaimTypes.AuthSource, AuthSources.Jira);

            if (isJiraUser)
            {
                return Redirect(jiraHomeHref);
            }

            return Redirect(dashboardHref);
        }

        return Redirect("/Identity/Account/Login");
    }

    [HttpGet("/" + ToolboxRouteSlugs.Pages.Privacy)]
    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.Privacy, Name = ToolboxRouteSlugs.RouteNames.PrivacyHtml)]
    public IActionResult Privacy()
    {
        return View();
    }

    [HttpGet("/" + ToolboxRouteSlugs.Pages.Error)]
    [HttpGet("/" + ToolboxRouteSlugs.HtmlPages.Error, Name = ToolboxRouteSlugs.RouteNames.ErrorHtml)]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    [ToolboxWeb.Web.Infrastructure.Web.NoScreenShell]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
