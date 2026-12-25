using ToolboxWeb.Web.Infrastructure.Ai;

namespace ToolboxWeb.Tests;

/// <summary>What must never leave in clear text, and what must stay readable. Every value here is made up.</summary>
public class AiRedactorTests
{
    [Theory]
    [InlineData("Server=10.0.0.5;Database=EMS;User Id=sa;Password=Abc@123;TrustServerCertificate=True", "Abc@123", "10.0.0.5")]
    [InlineData("chuỗi: Data Source=db01;Initial Catalog=ORG;uid=app;pwd=p@ss w0rd;", "p@ss w0rd", "db01")]
    [InlineData("DefaultEndpointsProtocol=https;AccountName=x;AccountKey=abcd1234==;EndpointSuffix=core", "abcd1234", "AccountName")]
    public void Masks_connection_strings_whole(string text, params string[] gone)
    {
        var result = AiRedactor.Redact(text);
        Assert.All(gone, x => Assert.DoesNotContain(x, result.Text));
        Assert.Equal(1, result.Masked[AiRedactor.Connection]);
    }

    [Theory]
    [InlineData("Password: Abc@123", "Abc@123")]
    [InlineData("password=Abc@123, đăng nhập lại", "Abc@123")]
    [InlineData("Mật khẩu là Hello2026!", "Hello2026!")]
    [InlineData("mật khẩu: \"hai từ\"", "hai từ")]
    [InlineData("tk admin mk: 123456", "123456")]
    [InlineData("user/pass: admin/Qwe!23", "Qwe!23")]
    [InlineData("{ \"api_key\": \"zzz-111\" }", "zzz-111")]
    [InlineData("client_secret=s3cr3t", "s3cr3t")]
    [InlineData("Mã PIN: 4821", "4821")]
    [InlineData("Authorization: Bearer abcdefgh12345678", "abcdefgh12345678")]
    [InlineData("curl -H 'Authorization: Basic dXNlcjpwYXNz'", "dXNlcjpwYXNz")]
    [InlineData("https://admin:matkhau@task.example.vn/browse/A-1", "matkhau")]
    [InlineData("khóa sk-" + "ant-api03-abcdefghijklmnop", "abcdefghijklmnop")]
    [InlineData("ghp" + "_abcdefghijklmnopqrst1234", "abcdefghijklmnop")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.abcDEF123_-x", "eyJzdWIi")]
    [InlineData("PAT của tôi NjE4MDk3" + "NzQ1OTk5OkVxYzBrT3Z4WmFhUUpLbE1OT1Bx xong", "NjE4MDk3")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIabc\n-----END RSA PRIVATE KEY-----", "MIIabc")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nMIIabc bị cắt", "MIIabc")]
    public void Masks_secrets(string text, string gone)
    {
        var result = AiRedactor.Redact(text);
        Assert.DoesNotContain(gone, result.Text);
        Assert.Contains("[SECRET]", result.Text);
        Assert.True(result.Masked[AiRedactor.Secret] >= 1);
    }

    [Theory]
    [InlineData("gửi cho nguyen.van-a@example.com.vn nhé", "gửi cho [EMAIL] nhé")]
    [InlineData("gọi 0912345678 hoặc 0912 345 678", "gọi [PHONE] hoặc [PHONE]")]
    [InlineData("sđt 091 234 5678.", "sđt [PHONE].")]
    [InlineData("+84 912 345 678", "[PHONE]")]
    [InlineData("văn phòng 028 3823 4567", "văn phòng [PHONE]")]
    public void Masks_people(string text, string expected) => Assert.Equal(expected, AiRedactor.Redact(text).Text);

    [Theory]
    [InlineData("Sửa lỗi màn hình đăng ký học phần, hạn 03-12-2026 10:30, ước lượng 4h.")]
    [InlineData("Lỗi ở src/ToolboxWeb.Web/Views/JiraCatalog/Index2.cshtml dòng 120")]
    [InlineData("Commit 9f86d081884c7d659a2feaa0c55ad015a3bf4f1b sửa sp_DanhSachSinhVien_LayTheoLop_V2")]
    [InlineData("Kiểm tra NTTM-1234, version 9.14.0, số tiền 1.250.000.000 đ, mã SV 2051120345")]
    [InlineData("Người dùng quên mật khẩu thì hiện màn hình đổi mật khẩu.")]
    [InlineData("SELECT * FROM SinhVien WHERE Khoa = 5 AND Lop = 'A1'")]
    public void Leaves_ordinary_text_alone(string text)
    {
        var result = AiRedactor.Redact(text);
        Assert.Equal(text, result.Text);
        Assert.Empty(result.Masked);
    }

    [Fact]
    public void Masking_twice_changes_nothing()
    {
        var once = AiRedactor.Redact("Password: a1\nmail a@b.vn, 0912345678, https://u:p@h/x, Server=a;Pwd=b;").Text;
        var twice = AiRedactor.Redact(once);
        Assert.Equal(once, twice.Text);
        Assert.Empty(twice.Masked);
    }

    [Fact]
    public void Long_hostile_text_is_quick()
    {
        var text = string.Concat(Enumerable.Repeat("a=b;Server=", 6000)) + new string('0', 20000) + new string('a', 20000) + "@";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        AiRedactor.Redact(text);
        Assert.True(clock.ElapsedMilliseconds < 5000, $"{clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Jira_html_becomes_lines_and_a_hidden_password_is_still_found()
    {
        var text = AiRedactor.PlainText("<p>Yêu&nbsp;cầu <b>gấp</b></p>\n<ul><li>Một</li><li>Hai &lt;x&gt;</li></ul><script>bad()</script><p>Mật khẩu: <b>Abc@123</b></p>");
        Assert.Equal("Yêu cầu gấp\n- Một\n- Hai <x>\n\nMật khẩu: Abc@123", text);
        Assert.DoesNotContain("Abc@123", AiRedactor.Redact(text).Text);
    }

    [Theory]
    [InlineData("https://ai.example.com/v1/", "https://ai.example.com/v1")]
    [InlineData("http://localhost:11434/v1", "http://localhost:11434/v1")]
    [InlineData("http://192.168.1.20:8000/v1", "http://192.168.1.20:8000/v1")]
    [InlineData("http://may-ai:8000/v1", "http://may-ai:8000/v1")]
    [InlineData("http://ai.example.com/v1", null)]
    [InlineData("http://172.32.0.1/v1", null)]
    [InlineData("https://user:pass@ai.example.com/v1", null)]
    [InlineData("https://ai.example.com/v1?key=1", null)]
    [InlineData("file:///c:/x", null)]
    [InlineData("ai.example.com", null)]
    public void Address_must_be_https_or_near(string value, string? expected) => Assert.Equal(expected, AiEndpoint.Normalize(value));
}
