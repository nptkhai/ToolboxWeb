using ToolboxWeb.Web.Services;
using ToolboxWeb.Web.ViewModels.Jira;
using Xunit;

namespace ToolboxWeb.Tests;

/// <summary>The JQL of the Issue search page.</summary>
public class JiraSearchQueryTests
{
    // A Friday; its week is 21 to 27 December.
    private static readonly DateTime Today = new(2026, 12, 25);

    private static string? Jql(JiraIssueSearchRequest request) => JiraSearchQuery.Build(request, Today)?.Jql;

    [Fact]
    public void NothingAsked_IsNoQuery()
    {
        Assert.Null(Jql(new JiraIssueSearchRequest()));
        Assert.Null(Jql(new JiraIssueSearchRequest { Text = "  ", Projects = ["", " "], Due = "range", UpdatedDays = -1 }));
        Assert.Null(Jql(new JiraIssueSearchRequest { Text = "[]" }));
        Assert.Null(Jql(new JiraIssueSearchRequest { Advanced = true, Jql = " ", Text = "ABC-1" }));
    }

    [Theory]
    [InlineData("ntum-1006", "key in (NTUM-1006) ORDER BY key ASC")]
    [InlineData("NTUM-1, ntum-2;NTUM-1", "key in (NTUM-1, NTUM-2) ORDER BY key ASC")]
    public void Keys_LeaveTheFiltersOut(string text, string expected)
    {
        var query = JiraSearchQuery.Build(new JiraIssueSearchRequest { Text = text, Assignees = ["currentUser()"], Due = "today" }, Today);
        Assert.Equal(expected, query!.Jql);
        Assert.True(query.ByKey);
    }

    [Fact]
    public void Number_IsAKeyOnlyInAChosenProject()
    {
        Assert.Equal("key in (AB-12, CD-12) ORDER BY key ASC", Jql(new JiraIssueSearchRequest { Text = "12", Projects = ["AB", "cd"] }));
        Assert.Contains("text ~ \"12\"", Jql(new JiraIssueSearchRequest { Text = "12" }));
    }

    [Fact]
    public void Words_LoseTheOperatorsOfJirasTextSearch()
    {
        Assert.Equal(
            "(summary ~ \"HUFI Lỗi xuất Excel*\" OR text ~ \"HUFI Lỗi xuất Excel\") ORDER BY updated DESC",
            Jql(new JiraIssueSearchRequest { Text = "[HUFI] Lỗi: xuất/Excel?" }));
        Assert.Equal("text ~ \"\\\"đăng ký học\\\"\" ORDER BY updated DESC", Jql(new JiraIssueSearchRequest { Text = "\"đăng ký học\"" }));
    }

    [Fact]
    public void Values_CannotLeaveTheirQuotes()
    {
        Assert.Equal(
            "project = \"A\\\" OR project = \\\"B\" AND status = \"back\\\\slash\" ORDER BY updated DESC",
            Jql(new JiraIssueSearchRequest { Projects = ["A\" OR project = \"B"], Statuses = ["back\\slash"] }));
        Assert.DoesNotContain("\" OR ", Jql(new JiraIssueSearchRequest { Text = "x\" OR assignee = \"y" })!.Replace("*\" OR text", string.Empty));
    }

    [Fact]
    public void Filters_AreJoined()
    {
        var jql = Jql(new JiraIssueSearchRequest
        {
            Projects = ["AB", "CD"], Statuses = ["To Do"], Assignees = ["currentUser()", "lan", "EMPTY"], Reporters = ["currentUser()"],
            Types = ["Bug"], SubTaskTypes = ["Meeting"], State = "open", UpdatedDays = 7
        });
        Assert.Equal(
            "project in (\"AB\", \"CD\") AND status = \"To Do\" AND (assignee in (currentUser(), \"lan\") OR assignee is EMPTY) AND reporter = currentUser() "
            + "AND issuetype = \"Bug\" AND \"Sub-task Type\" = \"Meeting\" AND statusCategory != Done AND updated >= -7d ORDER BY updated DESC", jql);
    }

    [Theory]
    [InlineData("overdue", "due < \"2026-12-25\" AND statusCategory != Done")]
    [InlineData("today", "due = \"2026-12-25\"")]
    [InlineData("week", "due >= \"2026-12-21\" AND due <= \"2026-12-27\"")]
    [InlineData("nextweek", "due >= \"2026-12-28\" AND due <= \"2027-01-03\"")]
    public void Due_FollowsToday(string due, string expected) =>
        Assert.Equal(expected + " ORDER BY due ASC, updated DESC", Jql(new JiraIssueSearchRequest { Due = due }));

    [Fact]
    public void Due_NoneAndRange()
    {
        Assert.Equal("due is EMPTY ORDER BY updated DESC", Jql(new JiraIssueSearchRequest { Due = "none" }));
        Assert.Equal("due <= \"2026-12-31\" ORDER BY due ASC, updated DESC", Jql(new JiraIssueSearchRequest { Due = "range", DueFrom = "31/12/2026", DueTo = "2026-12-31" }));
    }

    [Fact]
    public void OwnJql_GoesAsItIs() =>
        Assert.Equal("project = AB ORDER BY rank", Jql(new JiraIssueSearchRequest { Advanced = true, Jql = " project = AB ORDER BY rank ", Projects = ["CD"] }));
}
