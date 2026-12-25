using ToolboxWeb.Web.Infrastructure.Ai;

namespace ToolboxWeb.Tests;

public sealed class AiSourceFinderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("toolkit-source-").FullName;

    public AiSourceFinderTests()
    {
        for (var i = 0; i < 40; i++)
        {
            Write($"Common/Helper{i}.cs", "public class Helper { void Save() { } }\n// quản lý chung");
        }

        Write("Controllers/LopHocController.cs", string.Join('\n', Enumerable.Range(1, 200).Select(i => i == 150 ? "    public IActionResult ChuyenLopHoc(int id)" : $"    // line {i}")));
        Write("Sql/sp_GetHocVien.sql", "CREATE PROCEDURE sp_GetHocVien AS SELECT 1");
        Write("Views/diem.cshtml", "<h1>Bảng điểm học viên</h1>");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string path, string text)
    {
        var file = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private List<string> Paths(string title, string body = "") => AiSourceFinder.Find(_root, title, body, default).Pieces.Select(x => x.Path).ToList();

    [Fact]
    public void Vietnamese_words_find_names_written_without_accents()
    {
        var piece = AiSourceFinder.Find(_root, "Sửa chức năng chuyển lớp học", "", default).Pieces[0];
        Assert.Equal("Controllers/LopHocController.cs", piece.Path);
        Assert.InRange(150, piece.FirstLine, piece.LastLine);
        Assert.Equal(200, piece.LineCount);
        Assert.Contains("ChuyenLopHoc", piece.Text);
        Assert.Equal("Views/diem.cshtml", Paths("Bảng điểm")[0]);
    }

    [Fact]
    public void Names_of_code_in_the_description_count() => Assert.Equal("Sql/sp_GetHocVien.sql", Paths("Sửa lỗi", "Lỗi ở thủ tục sp_GetHocVien khi lọc")[0]);

    [Fact]
    public void Settings_libraries_and_generated_files_are_never_read()
    {
        foreach (var path in new[] { "appsettings.json", ".env", "web.config", "node_modules/a/LopHoc.js", "bin/LopHoc.cs", ".git/LopHoc.cs", "js/lophoc.min.js", "LopHoc.Designer.cs" })
        {
            Write(path, "ChuyenLopHoc LopHoc");
        }

        Assert.Equal(["Controllers/LopHocController.cs"], Paths("chuyển lớp học"));
    }

    [Fact]
    public void Nothing_related_gives_nothing()
    {
        Assert.Empty(Paths("Xuất hóa đơn"));
        Assert.Empty(Paths("Quản lý chung"));
        Assert.Empty(Paths("a"));
    }

    [Fact]
    public void Pieces_stay_within_the_limits()
    {
        for (var i = 0; i < 12; i++)
        {
            Write($"HoaDon/HoaDon{i}.cs", string.Join('\n', Enumerable.Repeat("var hoaDon = " + new string('x', 500), 60)));
        }

        var pieces = AiSourceFinder.Find(_root, "In hóa đơn", "", default).Pieces;
        Assert.NotEmpty(pieces);
        Assert.True(pieces.Count <= AiSourceFinder.MaxPieces && pieces.Sum(x => x.Text.Length) <= AiSourceFinder.MaxText);
    }
}
