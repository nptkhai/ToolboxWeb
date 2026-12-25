using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using ToolboxWeb.Web.Infrastructure.Time;
using ToolboxWeb.Web.ViewModels.Jira;

namespace ToolboxWeb.Web.Infrastructure.Jira;

// Files and comments of the sample issues (Jira__UseFakeData=true): one file of every kind the
// viewer knows, made here so no sample file ships with the app. A word in a comment, or in the name
// of a file, plays what a real Jira does on a bad day:
//   [refuse]   Jira answers 400, nothing is written
//   [lost]     written, but the answer never arrives
//   [gone]     no answer, and nothing was written
public sealed partial class FakeJiraClient
{
    private sealed record SampleFile(JiraAttachment Info, string IssueKey, bool Mine, Func<byte[]> Bytes);

    private const string Me = "Sample Jira User";
    private readonly List<SampleFile> _addedFiles = [];
    private readonly List<(string Key, string Id, string Body, DateTime At)> _addedComments = [];
    private int _written;
    private static readonly ConcurrentDictionary<(int Width, int Height, int Seed), byte[]> Pictures = new();

    // Samples differ from issue to issue but stay the same for one of them. Keys go up in threes; 0,
    // no files and no comments, for an issue made while trying the app.
    private static int SampleOf(JiraWorkIssue issue) => issue.CreatorName.Length > 0 ? 0 : int.Parse(issue.Key[(issue.Key.LastIndexOf('-') + 1)..], CultureInfo.InvariantCulture) / 3;

    private JiraWorkIssue SampleIssue(string issueKey) =>
        WorkIssues().FirstOrDefault(x => string.Equals(x.Key, issueKey, StringComparison.OrdinalIgnoreCase))
            ?? throw new JiraApiException(HttpStatusCode.NotFound, "{\"errorMessages\":[\"Issue Does Not Exist\"],\"errors\":{}}");

    private List<SampleFile> FilesOf(JiraWorkIssue issue)
    {
        var sample = SampleOf(issue);
        var files = new List<SampleFile>();

        void Add(string name, string type, Func<byte[]> bytes, bool thumbnail = false)
        {
            var id = (sample * 100 + files.Count + 1).ToString(CultureInfo.InvariantCulture);
            files.Add(new SampleFile(
                new JiraAttachment(id, name, bytes().Length, type, files.Count % 2 == 0 ? "Khai T. T." : "Tranh N. H.", AppClock.Now.AddDays(-3).AddMinutes(files.Count * 7), thumbnail),
                issue.Key, false, bytes));
        }

        if (sample % 3 != 0)
        {
            Add("Màn hình lỗi.png", "image/png", () => Picture(960, 540, sample % 4), thumbnail: true);
            Add("anh-doc.png", "image/png", () => Picture(360, 800, 5), thumbnail: true);
        }

        if (sample % 3 == 1)
        {
            Add("Danh sách sinh viên học kỳ 1 năm học 2026-2027 (bản đã đối chiếu).xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Workbook);
            Add("mo-ta-yeu-cau.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", Document);
            Add("bieu-mau.pdf", "application/pdf", PdfPage);
            Add("trang-luu.html", "text/html", () => Encoding.UTF8.GetBytes("<!DOCTYPE html>\n<title>Saved page</title>\n<script>window.top.__fakeJiraFile = true;</script>\n<p>Trang đã lưu</p>\n"));
        }

        if (sample % 3 == 2)
        {
            Add("script-cap-nhat.sql", "application/octet-stream", () => Encoding.UTF8.GetBytes("-- Cập nhật tín chỉ\nUPDATE HocPhan\nSET SoTinChi = 3\nWHERE MaHocPhan = N'INT101';\n"));
            Add("ket-qua.csv", "text/csv", () => Encoding.UTF8.GetBytes("Mã SV,Họ tên,Điểm\n2601,Nguyễn An,8.5\n2602,Trần Bình,7\n"));
            Add("phan-hoi.json", "application/json", () => Encoding.UTF8.GetBytes("{\"ok\":false,\"loi\":[\"Trùng mã\",\"Thiếu lớp\"]}"));
            Add("ghi-am.wav", "audio/wav", Tone);
            Add("nguon.zip", "application/zip", () => Zip(("readme.txt", "Tệp nén mẫu")));
            Add("anh-nen.svg", "image/svg+xml", () => Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"120\"><script>window.top.__fakeJiraFile = true;</script><rect width=\"200\" height=\"120\" fill=\"teal\"/></svg>"));
        }

        lock (_workLock)
        {
            return files.Concat(_addedFiles.Where(x => string.Equals(x.IssueKey, issue.Key, StringComparison.OrdinalIgnoreCase))).ToList();
        }
    }

    // As Jira writes a picture of the issue into its text: a small one that links to the file.
    private string PictureHtml(JiraAttachment file) =>
        $"<span class=\"image-wrap\"><a id=\"{file.Id}_thumb\" href=\"{BaseUrl}/secure/attachment/{file.Id}/{Uri.EscapeDataString(file.Name)}\" title=\"{WebUtility.HtmlEncode(file.Name)}\">"
        + $"<img src=\"{BaseUrl}/secure/thumbnail/{file.Id}/_thumb_{file.Id}.png\" style=\"border: 0px solid black\" /></a></span>";

    private string FileLinksHtml(JiraWorkIssue issue)
    {
        var files = FilesOf(issue);
        var html = new StringBuilder();
        if (files.FirstOrDefault(x => x.Info.HasThumbnail) is { } picture)
        {
            html.Append("<p>").Append(PictureHtml(picture.Info)).Append("</p>");
        }

        if (files.FirstOrDefault(x => x.Info.Name.EndsWith(".xlsx", StringComparison.Ordinal)) is { } sheet)
        {
            html.Append("<p>Danh sách ở file <span class=\"nobr\"><a href=\"").Append(BaseUrl).Append("/secure/attachment/").Append(sheet.Info.Id).Append('/')
                .Append(Uri.EscapeDataString(sheet.Info.Name)).Append("\" title=\"attached\">").Append(sheet.Info.Name)
                .Append("<sup><img class=\"rendericon\" src=\"").Append(BaseUrl).Append("/images/icons/link_attachment_7.gif\" height=\"7\" width=\"7\" alt=\"\" /></sup></a></span>.</p>");
        }

        return html.ToString();
    }

    private List<JiraIssueComment> CommentsOf(JiraWorkIssue issue)
    {
        var sample = SampleOf(issue);
        var comments = Enumerable.Range(0, sample % 4)
            .Select(i => new JiraIssueComment
            {
                Id = (sample * 100 + i + 1).ToString(CultureInfo.InvariantCulture),
                Author = i == 1 ? Me : i == 0 ? "Tranh N. H." : "Khai T. T.",
                Mine = i == 1,
                Created = AppClock.Now.AddHours(-(sample % 4 - i) * 5),
                BodyHtml = i switch
                {
                    0 => "<p>Nhờ xem lại giúp trường hợp <i>dữ liệu trống</i>.</p>",
                    1 => "<p>Đã kiểm tra, đang xử lý.</p>",
                    _ => "<p>Bản này chạy đúng rồi, cảm ơn bạn.</p>"
                }
            })
            .ToList();
        lock (_workLock)
        {
            comments.AddRange(_addedComments.Where(x => string.Equals(x.Key, issue.Key, StringComparison.OrdinalIgnoreCase))
                .Select(x => new JiraIssueComment { Id = x.Id, Author = Me, Mine = true, Created = x.At, BodyHtml = Rendered(issue, x.Body) }));
        }

        return comments;
    }

    // Enough of Jira's wiki text for a comment written here: lines, and !picture.png|thumbnail!.
    private string Rendered(JiraWorkIssue issue, string body)
    {
        var html = WebUtility.HtmlEncode(body).Replace("\n", "<br/>");
        foreach (var file in FilesOf(issue).Where(x => x.Info.HasThumbnail))
        {
            var name = WebUtility.HtmlEncode(file.Info.Name);
            html = html.Replace($"!{name}|thumbnail!", PictureHtml(file.Info)).Replace($"!{name}!", PictureHtml(file.Info));
        }

        return "<p>" + html + "</p>";
    }

    public async Task<JiraFileContent> OpenAttachmentAsync(string id, bool thumbnail, string? range, CancellationToken cancellationToken = default)
    {
        await Task.Delay(thumbnail ? 60 : 200, cancellationToken);
        var file = WorkIssues().SelectMany(FilesOf).FirstOrDefault(x => x.Info.Id == id && (!thumbnail || x.Info.HasThumbnail))
            ?? throw new JiraApiException(HttpStatusCode.NotFound, string.Empty);
        var bytes = thumbnail && file.Info.MimeType == "image/png" && !file.Mine ? Picture(200, 112, 4) : file.Bytes();
        // Only the form a player sends: bytes=from- and bytes=from-to.
        if (range?.Split('=') is ["bytes", var part] && part.Split('-') is [var first, var last] && long.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out var from))
        {
            var to = long.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out var end) ? Math.Min(end, bytes.Length - 1) : bytes.Length - 1;
            if (from <= to)
            {
                return new JiraFileContent(new MemoryStream(bytes, (int)from, (int)(to - from + 1)))
                {
                    StatusCode = 206, MimeType = file.Info.MimeType, Name = file.Info.Name, Length = to - from + 1,
                    ContentRange = string.Create(CultureInfo.InvariantCulture, $"bytes {from}-{to}/{bytes.Length}")
                };
            }
        }

        return new JiraFileContent(new MemoryStream(bytes)) { MimeType = file.Info.MimeType, Name = file.Info.Name, Length = bytes.Length };
    }

    public async Task<List<JiraIssueMark>> GetMarksAsync(IReadOnlyList<string> issueKeys, CancellationToken cancellationToken = default)
    {
        await Task.Delay(500, cancellationToken);
        return WorkIssues()
            .Where(x => issueKeys.Contains(x.Key, StringComparer.OrdinalIgnoreCase))
            .Select(x => (Issue: x, Comments: CommentsOf(x)))
            .Select(x => new JiraIssueMark(x.Issue.Key, x.Comments.Count, FilesOf(x.Issue).Count, x.Comments.Where(c => !c.Mine).Max(c => c.Created)))
            .ToList();
    }

    // Issues of the PSRL project can only be read, to see the screen without its writing part.
    public Task<JiraWriteRights> GetWriteRightsAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        var writable = SampleIssue(issueKey).Project != "PSRL";
        return Task.FromResult(new JiraWriteRights(writable, writable, 50L * 1024 * 1024));
    }

    public Task<List<JiraOwnComment>> GetOwnCommentsAsync(string issueKey, CancellationToken cancellationToken = default)
    {
        lock (_workLock)
        {
            return Task.FromResult(_addedComments.Where(x => string.Equals(x.Key, issueKey, StringComparison.OrdinalIgnoreCase)).Select(x => new JiraOwnComment(x.Id, x.Body)).ToList());
        }
    }

    public Task<List<JiraAttachment>> GetOwnAttachmentsAsync(string issueKey, CancellationToken cancellationToken = default) =>
        Task.FromResult(FilesOf(SampleIssue(issueKey)).Where(x => x.Mine).Select(x => x.Info).ToList());

    public async Task<string> AddCommentAsync(string issueKey, string body, CancellationToken cancellationToken = default)
    {
        await Task.Delay(400, cancellationToken);
        var issue = SampleIssue(issueKey);
        RefuseWhenAsked(body);
        string id;
        lock (_workLock)
        {
            id = (900000 + ++_written).ToString(CultureInfo.InvariantCulture);
            _addedComments.Add((issue.Key, id, body, AppClock.Now));
        }

        LoseWhenAsked(body);
        return id;
    }

    public async Task<JiraAttachment> AddAttachmentAsync(string issueKey, string name, string mimeType, Func<Stream> open, CancellationToken cancellationToken = default)
    {
        var issue = SampleIssue(issueKey);
        RefuseWhenAsked(name);
        using var copy = new MemoryStream();
        await using (var stream = open())
        {
            await stream.CopyToAsync(copy, cancellationToken);
        }

        await Task.Delay(400, cancellationToken);
        var bytes = copy.ToArray();
        JiraAttachment info;
        lock (_workLock)
        {
            var id = (900000 + ++_written).ToString(CultureInfo.InvariantCulture);
            info = new JiraAttachment(id, name, bytes.Length, mimeType, Me, AppClock.Now, mimeType.StartsWith("image/", StringComparison.Ordinal));
            _addedFiles.Add(new SampleFile(info, issue.Key, true, () => bytes));
        }

        LoseWhenAsked(name);
        return info;
    }

    private static void RefuseWhenAsked(string text)
    {
        if (text.Contains("[refuse]", StringComparison.OrdinalIgnoreCase))
        {
            throw new JiraApiException(HttpStatusCode.BadRequest, "{\"errorMessages\":[\"The sample Jira refuses this.\"],\"errors\":{}}");
        }

        if (text.Contains("[gone]", StringComparison.OrdinalIgnoreCase))
        {
            throw new HttpRequestException("The sample Jira does not answer.");
        }
    }

    private static void LoseWhenAsked(string text)
    {
        if (text.Contains("[lost]", StringComparison.OrdinalIgnoreCase))
        {
            throw new HttpRequestException("The sample Jira does not answer.");
        }
    }

    // ------------------------------------------------------------------ the sample files themselves

    private static byte[] Zip(params (string Name, string Text)[] parts)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in parts)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        }

        return stream.ToArray();
    }

    private const string RelationTypes = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static string Relations(params (string Id, string Type, string Target)[] items) =>
        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + string.Concat(items.Select(x => $"<Relationship Id=\"{x.Id}\" Type=\"{RelationTypes}/{x.Type}\" Target=\"{x.Target}\"/>")) + "</Relationships>";

    private static string ContentTypes(params (string Part, string Type)[] items) =>
        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
        + string.Concat(items.Select(x => $"<Override PartName=\"{x.Part}\" ContentType=\"application/vnd.openxmlformats-officedocument.{x.Type}+xml\"/>")) + "</Types>";

    private static byte[] Workbook()
    {
        const string Main = "xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"";
        static string Text(string at, string value) => $"<c r=\"{at}\" t=\"inlineStr\"><is><t>{WebUtility.HtmlEncode(value)}</t></is></c>";
        var rows = new StringBuilder("<row r=\"1\">" + Text("A1", "Danh sách sinh viên") + "</row><row r=\"2\">" + Text("A2", "Mã SV") + Text("B2", "Họ tên") + Text("C2", "Điểm") + "</row>");
        for (var i = 3; i <= 40; i++)
        {
            rows.Append(CultureInfo.InvariantCulture, $"<row r=\"{i}\">{Text("A" + i, "26" + i.ToString("000", CultureInfo.InvariantCulture))}{Text("B" + i, "Sinh viên " + (i - 2))}<c r=\"C{i}\"><v>{5 + i % 10 * 0.5}</v></c></row>");
        }

        return Zip(
            ("[Content_Types].xml", ContentTypes(("/xl/workbook.xml", "spreadsheetml.sheet.main"), ("/xl/worksheets/sheet1.xml", "spreadsheetml.worksheet"), ("/xl/worksheets/sheet2.xml", "spreadsheetml.worksheet"))),
            ("_rels/.rels", Relations(("rId1", "officeDocument", "xl/workbook.xml"))),
            ("xl/workbook.xml", $"<workbook {Main} xmlns:r=\"{RelationTypes}\"><sheets><sheet name=\"Học kỳ 1\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"Ghi chú\" sheetId=\"2\" r:id=\"rId2\"/></sheets></workbook>"),
            ("xl/_rels/workbook.xml.rels", Relations(("rId1", "worksheet", "worksheets/sheet1.xml"), ("rId2", "worksheet", "worksheets/sheet2.xml"))),
            ("xl/worksheets/sheet1.xml", $"<worksheet {Main}><sheetData>{rows}</sheetData><mergeCells count=\"1\"><mergeCell ref=\"A1:C1\"/></mergeCells></worksheet>"),
            ("xl/worksheets/sheet2.xml", $"<worksheet {Main}><sheetData><row r=\"1\">{Text("A1", "<b>Không phải HTML</b>")}</row></sheetData></worksheet>"));
    }

    private static byte[] Document()
    {
        const string Word = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
        static string Paragraph(string text, string style = "") => $"<w:p><w:r><w:rPr>{style}</w:rPr><w:t>{WebUtility.HtmlEncode(text)}</w:t></w:r></w:p>";
        static string Cell(string text) => "<w:tc><w:tcPr><w:tcW w:w=\"4000\" w:type=\"dxa\"/></w:tcPr>" + Paragraph(text) + "</w:tc>";
        const string Border = "w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"808080\"";
        return Zip(
            ("[Content_Types].xml", ContentTypes(("/word/document.xml", "wordprocessingml.document.main"))),
            ("_rels/.rels", Relations(("rId1", "officeDocument", "word/document.xml"))),
            ("word/_rels/document.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" "
                + $"Type=\"{RelationTypes}/hyperlink\" Target=\"javascript:window.top.__fakeJiraFile=true\" TargetMode=\"External\"/></Relationships>"),
            ("word/document.xml", $"<w:document {Word} xmlns:r=\"{RelationTypes}\"><w:body>"
                + Paragraph("Mô tả yêu cầu", "<w:b/><w:sz w:val=\"36\"/>")
                + Paragraph("Bổ sung chức năng tra cứu điểm theo học kỳ, gồm các bước dưới đây.")
                + $"<w:tbl><w:tblPr><w:tblW w:w=\"8000\" w:type=\"dxa\"/><w:tblBorders><w:top {Border}/><w:left {Border}/><w:bottom {Border}/><w:right {Border}/><w:insideH {Border}/><w:insideV {Border}/></w:tblBorders></w:tblPr><w:tblGrid><w:gridCol w:w=\"4000\"/><w:gridCol w:w=\"4000\"/></w:tblGrid>"
                + "<w:tr>" + Cell("Bước") + Cell("Nội dung") + "</w:tr><w:tr>" + Cell("1") + Cell("Chọn học kỳ") + "</w:tr></w:tbl>"
                + "<w:p><w:hyperlink r:id=\"rId1\"><w:r><w:t>Liên kết mẫu</w:t></w:r></w:hyperlink></w:p>"
                + "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\"/></w:sectPr></w:body></w:document>"));
    }

    private static byte[] PdfPage()
    {
        const string Text = "BT /F1 24 Tf 72 720 Td (Sample PDF attachment) Tj ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {Text.Length} >>\nstream\n{Text}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        ];
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var table = pdf.Length;
        pdf.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        offsets.ForEach(x => pdf.Append(CultureInfo.InvariantCulture, $"{x:D10} 00000 n \n"));
        pdf.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    /// <summary>One second of a 440 Hz tone.</summary>
    private static byte[] Tone()
    {
        const int Rate = 8000;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + Rate);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(Rate);
        writer.Write(Rate);
        writer.Write((short)1);
        writer.Write((short)8);
        writer.Write("data"u8);
        writer.Write(Rate);
        for (var i = 0; i < Rate; i++)
        {
            writer.Write((byte)(128 + 40 * Math.Sin(2 * Math.PI * 440 * i / Rate)));
        }

        return stream.ToArray();
    }

    /// <summary>A PNG that looks a little like a screen: a bar, a side column and lines, in a colour of its own.</summary>
    private static byte[] Picture(int width, int height, int seed) => Pictures.GetOrAdd((width, height, seed), x => Draw(x.Width, x.Height, x.Seed));

    private static byte[] Draw(int width, int height, int seed)
    {
        byte[] tint = [(byte)(60 + seed * 37 % 140), (byte)(80 + seed * 61 % 120), (byte)(120 + seed * 23 % 110)];
        var raw = new byte[height * (1 + width * 3)];
        for (var y = 0; y < height; y++)
        {
            var row = y * (1 + width * 3);
            for (var x = 0; x < width; x++)
            {
                var strong = y < 48 || x < width / 6;
                var line = !strong && y % 36 is > 12 and < 22 && x > width / 6 + 20 && x < width - 40 - y * 7 % 160;
                for (var c = 0; c < 3; c++)
                {
                    raw[row + 1 + x * 3 + c] = strong ? tint[c] : line ? (byte)170 : (byte)248;
                }
            }
        }

        using var stream = new MemoryStream();
        stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk("IHDR", [.. BigEndian(width), .. BigEndian(height), 8, 2, 0, 0, 0]);
        using (var packed = new MemoryStream())
        {
            using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            {
                zlib.Write(raw);
            }

            Chunk("IDAT", packed.ToArray());
        }

        Chunk("IEND", []);
        return stream.ToArray();

        static byte[] BigEndian(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

        void Chunk(string type, byte[] data)
        {
            byte[] body = [.. Encoding.ASCII.GetBytes(type), .. data];
            var crc = 0xFFFFFFFFu;
            foreach (var b in body)
            {
                crc ^= b;
                for (var i = 0; i < 8; i++)
                {
                    crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
                }
            }

            stream.Write(BigEndian(data.Length));
            stream.Write(body);
            stream.Write(BigEndian((int)~crc));
        }
    }
}
