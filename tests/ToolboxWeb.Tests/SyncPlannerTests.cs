using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Services.Sync;

namespace ToolboxWeb.Tests;

/// <summary>What a sync decides for one item, row by row as docs/BACKUP_SYNC.md lists them.</summary>
public sealed class SyncPlannerTests
{
    private static readonly DateTime Noon = new(2026, 12, 25, 5, 0, 0, DateTimeKind.Utc);

    private static SyncMark Mark(string key, string hash, int minutes = 0, string kind = SyncKinds.Todo, string? parent = null, int count = 0) =>
        new(kind, key, hash, Noon.AddMinutes(minutes), null, parent, key, count, null);

    private static SyncPlan Plan(SyncMark[] here, SyncMark[] there, (string Key, string Local, string Remote)[] known, SyncDirection direction = SyncDirection.Both, TimeSpan ahead = default, string kind = SyncKinds.Todo) =>
        SyncPlanner.Plan(here, there, known.ToDictionary(x => (kind, x.Key), x => (x.Local, x.Remote)), direction, ahead);

    private static SyncStep? One(string? here, string? there, bool known, SyncDirection direction = SyncDirection.Both, int hereMinutes = 0, int thereMinutes = 0, TimeSpan ahead = default) =>
        Plan(here is null ? [] : [Mark("a", here, hereMinutes)], there is null ? [] : [Mark("a", there, thereMinutes)], known ? [("a", "old", "old")] : [], direction, ahead).Steps.SingleOrDefault();

    [Theory]
    // here, there, known before → what happens
    [InlineData("old", "old", true, null)]
    [InlineData("new", "old", true, SyncAction.Push)]
    [InlineData("old", "new", true, SyncAction.Pull)]
    [InlineData("new", null, false, SyncAction.Push)]
    [InlineData(null, "new", false, SyncAction.Pull)]
    [InlineData(null, "old", true, SyncAction.DeleteRemote)]
    [InlineData("old", null, true, SyncAction.DeleteLocal)]
    [InlineData(null, "new", true, SyncAction.Pull)]
    [InlineData("new", null, true, SyncAction.Push)]
    [InlineData("same", "same", true, SyncAction.Remember)]
    [InlineData("same", "same", false, SyncAction.Remember)]
    public void One_side_changed(string? here, string? there, bool known, SyncAction? expected)
    {
        var step = One(here, there, known);
        Assert.Equal(expected, step?.Action);
        Assert.False(step?.Conflict ?? false);
    }

    [Theory]
    [InlineData(5, 0, true)]
    [InlineData(0, 5, true)]
    [InlineData(5, 0, false)]
    public void The_newer_of_two_changes_wins(int here, int there, bool known)
    {
        var step = One("mine", "theirs", known, hereMinutes: here, thereMinutes: there)!;
        Assert.Equal(here > there ? SyncAction.Push : SyncAction.Pull, step.Action);
        Assert.True(step.Conflict);
    }

    [Fact]
    public void A_clock_that_is_ahead_does_not_win()
    {
        // Changed here 2 minutes later, but the site's clock is 10 minutes ahead.
        Assert.Equal(SyncAction.Pull, One("mine", "theirs", true, hereMinutes: 2, thereMinutes: 10)!.Action);
        Assert.Equal(SyncAction.Push, One("mine", "theirs", true, hereMinutes: 2, thereMinutes: 10, ahead: TimeSpan.FromMinutes(10))!.Action);
    }

    [Theory]
    [InlineData("new", "old", SyncDirection.Pull)]
    [InlineData(null, "old", SyncDirection.Pull)]
    [InlineData("mine", "theirs", SyncDirection.Pull)]
    [InlineData("old", "new", SyncDirection.Push)]
    [InlineData("old", null, SyncDirection.Push)]
    [InlineData("mine", "theirs", SyncDirection.Push)]
    public void One_way_leaves_the_other_way_alone(string? here, string? there, SyncDirection direction) =>
        Assert.Equal(SyncAction.Hold, One(here, there, true, direction)!.Action);

    [Fact]
    public void Settings_and_activity_are_never_deleted()
    {
        foreach (var kind in new[] { SyncKinds.JiraSettings, SyncKinds.AiRules, SyncKinds.Activity })
        {
            Assert.Equal(SyncAction.Push, Plan([Mark("a", "old", kind: kind)], [], [("a", "old", "old")], kind: kind).Steps.Single().Action);
            Assert.Equal(SyncAction.Pull, Plan([], [Mark("a", "old", kind: kind)], [("a", "old", "old")], kind: kind).Steps.Single().Action);
        }
    }

    [Fact]
    public void Rules_for_AI_are_mixed_when_both_changed() =>
        Assert.Equal(SyncAction.Merge, Plan([Mark("me", "mine", kind: SyncKinds.AiRules)], [Mark("me", "theirs", kind: SyncKinds.AiRules)], [("me", "old", "old")], kind: SyncKinds.AiRules).Steps.Single().Action);

    [Theory]
    [InlineData("changed", "s", true)]
    [InlineData("s", "s", false)]
    public void A_group_stays_with_a_sub_note_that_stays(string child, string childBefore, bool stays)
    {
        // The site deleted the group; here somebody edited the sub-note since.
        var plan = Plan(
            [Mark("group", "g", kind: SyncKinds.Note), Mark("sub", child, kind: SyncKinds.Note, parent: "group")], [],
            [("group", "g", "g"), ("sub", childBefore, childBefore)], kind: SyncKinds.Note);
        Assert.All(plan.Steps, x => Assert.Equal(stays ? SyncAction.Push : SyncAction.DeleteLocal, x.Action));

        // The same the other way round.
        plan = Plan(
            [], [Mark("group", "g", kind: SyncKinds.Note), Mark("sub", child, kind: SyncKinds.Note, parent: "group")],
            [("group", "g", "g"), ("sub", childBefore, childBefore)], kind: SyncKinds.Note);
        Assert.All(plan.Steps, x => Assert.Equal(stays ? SyncAction.Pull : SyncAction.DeleteRemote, x.Action));
    }

    [Theory]
    [InlineData(3, 4, false)] // a few items: deleting most of them is nothing unusual
    [InlineData(4, 10, true)] // more than a quarter
    [InlineData(4, 100, false)]
    [InlineData(21, 1000, true)] // many, whatever the share
    public void Many_deletions_are_shown_first(int deleted, int of, bool large)
    {
        var here = Enumerable.Range(0, of).Select(i => Mark("k" + i, "x")).ToArray();
        Assert.Equal(large, Plan(here, here[deleted..], here.Select(x => (x.Key, "x", "x")).ToArray()).Large);
        Assert.Equal(large, Plan(here[deleted..], here, here.Select(x => (x.Key, "x", "x")).ToArray()).Large);
    }

    [Fact]
    public void Uses_go_to_the_side_that_counted_fewer()
    {
        var plan = Plan([Mark("a", "x", count: 5), Mark("b", "x", count: 1)], [Mark("a", "x", count: 2), Mark("b", "x", count: 7)], [("a", "x", "x"), ("b", "x", "x")]);
        Assert.Empty(plan.Steps);
        Assert.Equal(("a", 5), plan.CountsThere.Select(x => (x.Key, x.Count)).Single());
        Assert.Equal(("b", 7), plan.CountsHere.Select(x => (x.Key, x.Count)).Single());
    }

    [Fact]
    public void What_both_deleted_is_forgotten() =>
        Assert.Equal((SyncKinds.Todo, "a"), Plan([], [], [("a", "old", "old")]).Forget.Single());
}
