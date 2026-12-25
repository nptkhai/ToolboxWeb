using System.Text.Json;
using ToolboxWeb.Web.Constants;
using ToolboxWeb.Web.Infrastructure.Ai;
using ToolboxWeb.Web.Services.Ai;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Tests;

/// <summary>The three Jira features without Jira and without AI: what is sent, how answers are read, how estimates are judged.</summary>
public class AiJiraTests
{
    private static readonly Dictionary<string, string> Sources = new() { ["C1"] = "bình luận 20/12/2026", ["NTTM-5"] = "NTTM-5" };

    private static JiraWorkIssue Done(string key, string title, double hours = 2, int day = 1, string project = "NTTM") => new()
    {
        Key = key, Summary = title, Project = project, SpentSeconds = (long)(hours * 3600), EstimateSeconds = 7200, Updated = new DateTime(2026, 12, day)
    };

    // ------------------------------------------------------------------ answers

    [Fact]
    public void Estimate_is_rounded_ordered_and_names_only_known_work()
    {
        var answer = Assert.IsType<AiEstimateAnswer>(AiAnswers.Read(AiFeatures.Estimate,
            """{"hours":4.3,"low":6,"high":1,"confidence":"sure","reasons":["a",""," b "],"similar":["nttm-5","NTTM-5","ABC-1"]}""", Sources));
        Assert.Equal((4.5m, 4.5m, 4.5m, "low"), (answer.Hours, answer.Low, answer.High, answer.Confidence));
        Assert.Equal(["a", "b"], answer.Reasons);
        Assert.Equal(["NTTM-5"], answer.Similar);
    }

    [Theory]
    [InlineData(0.1, 0.25)]
    [InlineData(1.6, 1.5)]
    [InlineData(1.9, 2)]
    [InlineData(7.3, 7.5)]
    public void Hours_people_would_write(double hours, double expected) => Assert.Equal((decimal)expected, AiAnswers.Round((decimal)hours));

    [Theory]
    [InlineData(AiFeatures.Estimate, """{"hours":0,"low":0,"high":0,"confidence":"low","reasons":[],"similar":[]}""")]
    [InlineData(AiFeatures.Estimate, """{"hours":9999,"low":0,"high":0,"confidence":"low","reasons":[],"similar":[]}""")]
    [InlineData(AiFeatures.Estimate, """{"hours":"4","low":0,"high":0,"confidence":"low","reasons":[],"similar":[]}""")]
    [InlineData(AiFeatures.Estimate, """{"hours":4}""")]
    [InlineData(AiFeatures.Summary, """{"request":"","decided":[],"open":[],"next":[]}""")]
    [InlineData(AiFeatures.Summary, """{"request":"x","decided":"none","open":[],"next":[]}""")]
    [InlineData(AiFeatures.Worklog, """{"text":null}""")]
    [InlineData(AiFeatures.Worklog, "Đã sửa lỗi.")]
    [InlineData(AiFeatures.Worklog, "[]")]
    public void Unusable_answers_are_refused(string feature, string text) =>
        Assert.Equal(AiErrorKind.BadReply, Assert.Throws<AiException>(() => AiAnswers.Read(feature, text, Sources)).Kind);

    [Fact]
    public void Summary_shows_only_sources_that_were_sent()
    {
        var answer = Assert.IsType<AiSummaryAnswer>(AiAnswers.Read(AiFeatures.Summary,
            """{"request":"Sửa lỗi","decided":[{"text":"Làm A","source":"[c1]"},{"text":"Làm B","source":"C9"},{"text":" ","source":"C1"}],"open":[],"next":[{"text":"Hỏi lại","source":""}]}""", Sources));
        Assert.Equal([new AiPoint("Làm A", "bình luận 20/12/2026"), new AiPoint("Làm B", null)], answer.Decided);
        Assert.Equal([new AiPoint("Hỏi lại", null)], answer.Next);
    }

    [Fact]
    public void Worklog_in_a_markdown_block_is_read_and_a_long_one_is_cut()
    {
        Assert.Equal("Đã sửa.", ((AiWorklogAnswer)AiAnswers.Read(AiFeatures.Worklog, "```json\n{\"text\":\"Đã sửa.\"}\n```", Sources)!).Text);
        var text = JsonSerializer.Serialize(new { text = new string('a', 5000) });
        Assert.Equal(AiAnswers.MaxLogLength + 1, ((AiWorklogAnswer)AiAnswers.Read(AiFeatures.Worklog, text, Sources)!).Text.Length);
    }

    /// <summary>Strict schemas: every object closed and every field required, or the services refuse them.</summary>
    [Fact]
    public void Schemas_are_strict()
    {
        void Check(JsonElement schema)
        {
            if (schema.TryGetProperty("items", out var items))
            {
                Check(items);
            }

            if (schema.GetProperty("type").GetString() != "object")
            {
                return;
            }

            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            var fields = schema.GetProperty("properties").EnumerateObject().ToList();
            Assert.Equal(fields.Select(x => x.Name).Order(), schema.GetProperty("required").EnumerateArray().Select(x => x.GetString()).Order());
            fields.ForEach(x => Check(x.Value));
        }

        foreach (var schema in new[] { AiAnswers.EstimateSchema, AiAnswers.SummarySchema, AiAnswers.WorklogSchema })
        {
            Check(JsonDocument.Parse(schema.ToJsonString()).RootElement);
        }
    }

    // ------------------------------------------------------------------ similar work and the check

    [Fact]
    public void Similar_work_ignores_accents_and_case_and_needs_logged_time()
    {
        var list = AiJiraRules.Similar("Sửa lỗi Đăng ký học phần", "NTTM",
        [
            Done("NTTM-1", "Báo cáo tài chính", day: 9),
            Done("NTTM-2", "sua loi dang ky hoc phan"),
            Done("ABC-3", "Đăng ký học phần", project: "ABC"),
            Done("NTTM-4", "Sửa lỗi đăng ký học phần", hours: 0),
            .. Enumerable.Range(10, 20).Select(i => Done("NTTM-" + i, "Việc khác"))
        ]);
        Assert.Equal(AiJiraRules.MaxSimilar, list.Count);
        Assert.Equal(["NTTM-2", "ABC-3", "NTTM-1"], list.Take(3).Select(x => x.Key));
    }

    [Theory]
    [InlineData("4h", 4)]
    [InlineData("1d 2h", 10)]
    [InlineData("1w", 40)]
    [InlineData("1.5h", 1.5)]
    [InlineData("30m", 0.5)]
    public void Estimates_as_hours(string text, double expected) => Assert.Equal((decimal)expected, AiJiraRules.HoursOf(text, 8));

    [Theory]
    [InlineData("")]
    [InlineData("4")]
    [InlineData("4h; drop table")]
    public void Not_an_estimate(string text) => Assert.Null(AiJiraRules.HoursOf(text, 8));

    [Fact]
    public void The_check_passes_only_with_enough_rows_and_no_worse_than_the_person()
    {
        static (decimal, decimal, decimal)[] Rows(int count, decimal mine, decimal ai) => Enumerable.Repeat((mine, ai, 4m), count).ToArray();
        Assert.Equal((2m, 1m, 0, true), AiJiraRules.Judge(Rows(10, 6, 5)));
        Assert.True(AiJiraRules.Judge(Rows(10, 6, 2)).Passed);
        Assert.False(AiJiraRules.Judge(Rows(10, 5, 6)).Passed);
        Assert.False(AiJiraRules.Judge(Rows(9, 6, 5)).Passed);
        // Logs that repeat the estimate: the person cannot be beaten, and the page says so.
        Assert.Equal((0m, 1m, 12, false), AiJiraRules.Judge(Rows(12, 4, 5)));
    }

    // ------------------------------------------------------------------ the text of an issue

    private static AiIssueText Text(JiraIssueDetail detail, DateTime? until = null, int maxComments = 20, int room = 16000)
    {
        var text = new AiIssueText(new TestTexts());
        text.Body(detail, new JiraWorkIssue { Key = "NTTM-1", Assignee = "An Nguyễn", Reporter = "Bình Trần" }, 50, maxComments, room, until);
        return text;
    }

    private static JiraIssueComment Comment(string author, int day, string html) => new() { Author = author, Created = new DateTime(2026, 12, day), BodyHtml = html };

    [Fact]
    public void People_are_named_by_their_part_and_comments_get_labels_oldest_first()
    {
        var text = Text(new JiraIssueDetail
        {
            DescriptionHtml = "<p>Mô tả</p>",
            Comments = [Comment("An Nguyễn", 5, "<p>Xong A</p>"), Comment("Bình Trần", 2, "<p>Cần A</p>"), Comment("Chi Lê", 3, "<p>Thêm B</p>"), Comment("Chi Lê", 4, "<p></p>")]
        });
        var result = text.ToString();
        Assert.DoesNotContain("Nguyễn", result);
        Assert.DoesNotContain("Trần", result);
        Assert.DoesNotContain("Lê", result);
        Assert.Contains("[C1] 02/12/2026, Ai.Label.Role.reporter: Cần A", result);
        Assert.Contains("[C2] 03/12/2026, Ai.Label.Role.other: Thêm B", result);
        Assert.Contains("[C3] 05/12/2026, Ai.Label.Role.assignee: Xong A", result);
        Assert.Equal(["C1", "C2", "C3"], text.Sources.Keys);
        Assert.Empty(text.Notes);
    }

    [Fact]
    public void Someone_mentioned_is_named_by_their_part_and_a_picture_leaves_a_mark()
    {
        static string Person(string name) => $"<a href=\"https://jira.test/secure/ViewProfile.jspa?name=x\" class=\"user-hover\" rel=\"x\">{name}</a>";
        var text = Text(new JiraIssueDetail
        {
            DescriptionHtml = "<p><span class=\"image-wrap\"><img src=\"a.png\" width=\"900\"></span></p>",
            Comments =
            [
                Comment("Chi L&ecirc;", 2, $"<p>{Person("B&igrave;nh Trần")} hỏi {Person("Chi Lê")} và {Person("An Nguyễn")} <img class=\"emoticon\" src=\"s.png\"></p>"),
                Comment("Chi Lê", 3, "<p><img src=\"b.png\"/></p>"),
                Comment("Chi Lê", 4, "<p><a href=\"https://jira.test/browse/A-1\" class=\"issue-link\">A-1</a> <img class=\"rendericon\" src=\"i.png\"></p>")
            ]
        }).ToString();
        Assert.Contains("Ai.Label.Description:\nAi.Label.Picture\n", text);
        Assert.Contains("other: @Ai.Label.Role.reporter hỏi @Ai.Label.Role.other và @Ai.Label.Role.assignee\n", text);
        Assert.Contains("[C2] 03/12/2026, Ai.Label.Role.other: Ai.Label.Picture", text);
        Assert.EndsWith("other: A-1", text);
        foreach (var name in new[] { "Nguyễn", "Trần", "Lê" })
        {
            Assert.DoesNotContain(name, text);
        }
    }

    [Fact]
    public void Later_comments_stay_out_of_the_check()
    {
        var text = Text(new JiraIssueDetail { Comments = [Comment("x", 2, "trước"), Comment("x", 9, "sau khi làm mất 7h")] }, until: new DateTime(2026, 12, 5)).ToString();
        Assert.Contains("trước", text);
        Assert.DoesNotContain("7h", text);
    }

    [Fact]
    public void What_is_left_out_is_told()
    {
        var comments = Enumerable.Range(1, 5).Select(i => Comment("x", i, "bình luận " + i)).ToList();
        var text = Text(new JiraIssueDetail { DescriptionHtml = new string('d', 80), Comments = comments }, maxComments: 2);
        Assert.Equal(["Ai.Note.DescriptionCut(NTTM-1)", "Ai.Note.CommentsCut(NTTM-1,2,5)"], text.Notes);
        Assert.Contains("bình luận 5", text.ToString());
        Assert.DoesNotContain("bình luận 3", text.ToString());
        // One comment longer than the room is cut, not dropped.
        Assert.Contains("aaaaaaaaaa…", Text(new JiraIssueDetail { Comments = [Comment("x", 1, new string('a', 30))] }, room: 10).ToString());
    }
}
