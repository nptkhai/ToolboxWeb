# AI trong Toolkit: kế hoạch, quyết định và trạng thái

Chủ dự án duyệt ngày 24/12/2026. Làm từng giai đoạn; xong một giai đoạn thì dừng để chủ dự án xem.

## Quyết định của chủ dự án (24/12/2026)

- Nguồn AI: **API key trước**, agent CLI trên máy (codex, claude) sau.
- Chế độ: **Desktop trước, IIS sau**. Bản Web không có AI.
- Nội dung Jira được gửi ra dịch vụ AI bên ngoài, với điều kiện **che dữ liệu nhạy cảm và cho xem trước**.
- Tính năng đầu tiên: ước lượng giờ ở màn Yêu cầu, tóm tắt issue, soạn nội dung log work.

## Nguyên tắc cố định

1. **AI không ghi gì.** Kết quả chỉ vào ô nhập sau khi người dùng bấm "Dùng"; ghi Jira vẫn qua hộp thoại xác nhận sẵn có.
2. **Xem gì gửi nấy** (trừ MCP của GĐ 4: ứng dụng AI hỏi và nhận ngay, nên phần đó tắt mặc định và trang nói rõ). `AiTaskService.PrepareAsync` che và giữ nội dung ở máy chủ 10 phút (`AiPreviewStore`); `RunAsync` chỉ nhận mã bản xem trước, không nhận nội dung.
3. **Không tự chuyển dịch vụ.** Kết nối lỗi thì trang hỏi "Thử bằng …": tự chuyển nghĩa là gửi dữ liệu tới nơi người dùng chưa thấy.
4. **Chữ từ Jira là dữ liệu, không phải lệnh.** Model không được cấp công cụ; câu trả lời hiện bằng `textContent`.
5. **Không lưu nội dung gửi và nhận**, kể cả trong log. Bảng `AiRuns` chỉ có số liệu.

## Các giai đoạn

| GĐ | Việc | Trạng thái |
|---|---|---|
| 1 | Nền (DB, khóa mã hóa, che dữ liệu, bộ nối) và tab Kết nối AI | **Đã làm 24/12/2026** |
| 2 | Ước lượng giờ, tóm tắt issue, soạn log work; mỗi tính năng chọn kết nối riêng | **Đã làm 24/12/2026**, chưa gọi dịch vụ thật |
| 3 | Agent CLI trên máy: codex, claude (chỉ Desktop); đọc source khi gợi ý giờ | **Đã làm 24/12/2026**; Codex đã gọi thật, Claude Code chưa (chưa đăng nhập) |
| 4 | Toolkit làm MCP server chỉ đọc (chỉ Desktop) | **Đã làm 24/12/2026**; Codex đã hỏi thật trên Jira giả, Claude Desktop chưa thử |
| 5 | Trợ lý hỏi đáp Jira, nối MCP bên ngoài, bản IIS | Chưa, chốt lại sau |

Chi tiết cho giai đoạn sau:

- **GĐ 5, bản IIS:** nâng .NET 10 trước (.NET 9 hết hỗ trợ từ 10/11/2026).

## Giai đoạn 1: đang có gì

- **Tab "Kết nối AI"** ở `/catalogs.html`, cạnh Thiết lập. Chỉ hiện khi `AiAccess.IsAllowed` (Desktop); nơi khác `/Ai/*` trả 404.
  - Bật/tắt AI (mặc định **tắt**).
  - Kết nối: thêm, sửa, xóa, kiểm tra, bật/tắt, đổi thứ tự (kéo hoặc nút mũi tên).
  - Gửi thử: dán chữ, xem phần bị che, gửi, hủy, thử bằng kết nối kế.
  - Giới hạn: dự án không được gửi, số lượt mỗi ngày (mặc định 100), số lượt cùng lúc (mặc định 2).
  - Đã dùng trong 30 ngày, chi phí ước tính theo `Services/Ai/AiPricing.cs`.
- **Dịch vụ:** Claude (SDK Anthropic, luôn ở `api.anthropic.com`) và OpenAI hoặc máy chủ cùng API ở địa chỉ khác (Ollama, LM Studio, vLLM…). Địa chỉ http chỉ nhận cho máy này và mạng nội bộ. Biến môi trường `ANTHROPIC_*` trên máy không đổi được nơi nhận hay khóa.
- **Khóa API:** mã hóa bằng Data Protection theo từng người dùng, không trả về trang, không vào `toolkit.export`. Đổi dịch vụ hoặc địa chỉ thì phải nhập lại khóa.
- **Kiểm tra kết nối** chỉ hỏi danh sách model: không tốn tiền, không gửi nội dung.

## Giai đoạn 2: đang có gì

Mọi tính năng đi một đường: bấm nút, Toolkit đọc Jira và che dữ liệu, hiện đúng nội dung sẽ gửi, bấm gửi, xem kết quả, bấm "Dùng" nếu muốn (có "Hoàn lại").

- **Gợi ý giờ** (màn Yêu cầu: tạo một subtask, và từng dòng khi tiếp nhận nhiều issue).
  - Gửi: tiêu đề đang gõ, mô tả và bình luận của issue cha, tối đa 8 subtask tương tự chính người dùng đã xong (ước lượng và giờ đã log).
  - Trả: số giờ, khoảng thấp đến cao, độ tin cậy, lý do, mã việc đã so.
  - Khi tạo subtask, Toolkit ghi lại số giờ AI đề xuất và số giờ thật sự dùng (`AiRuns.SuggestedHours`, `UsedHours`).
- **Tóm tắt issue** (chi tiết ở màn Yêu cầu và Quy trình): yêu cầu, đã chốt, còn vướng, việc tiếp theo; ý lấy từ bình luận thì kèm ngày. Subtask thì đọc cả issue cha. Kết quả giữ tới khi đóng trang.
- **Soạn nội dung log** (hộp thoại log giờ, dùng chung Yêu cầu, Quy trình, Lập lịch): từ tiêu đề, lịch sử trạng thái và các log trước của chính người dùng.
- **Chọn kết nối riêng** cho từng tính năng ở "Thiết lập dùng AI"; kết nối đó tắt thì dùng kết nối đang bật trên cùng.
- **Kiểm tra độ chính xác của gợi ý giờ** (tab Kết nối AI): hỏi lại tối đa 20 subtask đã xong gần nhất, chỉ cho AI biết việc đã xong và bình luận đã có **trước khi** subtask được tạo, rồi so độ lệch trung bình với giờ đã log.
  - Đạt khi có từ 10 kết quả và AI không lệch hơn người dùng. Đạt thì mở nút "Gợi ý giờ cho tất cả" khi tiếp nhận nhiều issue, chỉ với đúng kết nối và model đã kiểm.
  - **Giới hạn cần biết:** hộp thoại log điền sẵn ước lượng làm giờ log, nên nhiều việc có giờ log đúng bằng ước lượng và người dùng gần như "không lệch". Trang báo rõ có bao nhiêu việc như vậy. Mô tả issue sửa sau khi tạo subtask thì không loại ra được.

Quyết định khi làm:

- Người trong issue được gửi bằng vai trò (người báo cáo, người thực hiện, người khác), không gửi tên. Tên nằm trong chữ của mô tả hay bình luận thì vẫn đi.
- Dự án bị cấm: không đọc Jira, không gửi, và không xuất hiện trong danh sách việc tương tự.
- Mô tả dài hơn 12.000 ký tự, bình luận quá 20 cái hoặc 16.000 ký tự thì cắt bớt, và bản xem trước nói rõ.
- Mã issue và nhãn bình luận AI trả về mà không có trong nội dung đã gửi thì bị bỏ (`AiAnswers`).

## Giai đoạn 3: đang có gì

- **Hai loại kết nối mới, không cần khóa:** Codex và Claude Code đã cài trên máy, dùng đăng nhập sẵn có và tính vào gói của người dùng. Mọi tính năng của GĐ 2 dùng được chúng như kết nối thường.
- **Mục "Chương trình AI trên máy này"** trong tab Kết nối AI: đã cài chưa, phiên bản, ở đâu, đã đăng nhập chưa, lệnh đăng nhập để chép. Toolkit không tự đăng nhập và không đọc file đăng nhập.
- **Dò chương trình** (`Infrastructure/Ai/Cli/AiCliPrograms.cs`): các thư mục cài quen thuộc và PATH, chỉ nhận `.exe`, lấy bản **mới nhất**. Trên máy chủ dự án, Codex trong PATH (0.142.3) quá cũ nên tài khoản ChatGPT không dùng được model nào; bản đi kèm ứng dụng Codex (0.180) thì được.
- **Chạy** (`CliProcess`): không qua shell, nội dung qua stdin, thư mục tạm rỗng, bỏ các biến `ANTHROPIC*`, `CLAUDE*`, `OPENAI*`, `CODEX*` (trừ nơi chứa đăng nhập), tối đa 5 phút, hủy thì dừng cả tiến trình con.
- **Đọc source khi gợi ý giờ** (mặc định tắt): chọn một thư mục, Toolkit tự tìm tối đa 6 đoạn, tổng 12.000 ký tự (`AiSourceFinder`), rồi đưa vào bản xem trước. Dùng được với mọi loại kết nối. Dừng sau 8 giây và nói rõ nếu thư mục quá lớn.

Quyết định khi làm:

- **Khác kế hoạch:** kế hoạch cho CLI công cụ chỉ đọc để tự đọc source. Đã thử trên máy: sandbox của Codex trên Windows bắt buộc cho đọc **cả ổ đĩa** ("elevated Windows sandbox requires effective `:root` read access"), nên không giữ được trong một thư mục. Vì vậy Toolkit tự chọn đoạn mã và người dùng thấy trước; model vẫn không có công cụ.
- Codex không có một công tắc tắt hết công cụ. Toolkit tắt từng tính năng mà bản đang cài có; bản không tắt được `shell_tool` thì không dùng. Model vẫn định dùng công cụ thì Toolkit dừng ngay (`CliToolUse`).
- Codex luôn gửi kèm `AGENTS.md` trong thư mục `.codex` của người dùng, kể cả với `--ignore-user-config`. Không tắt được, nên bản xem trước nói rõ.
- Không dùng `claude --bare`: chế độ đó bỏ qua đăng nhập gói thuê bao.
- Kiểm tra độ chính xác 20 subtask **không** gửi source: mã hôm nay đã chứa việc làm xong.
- File cấu hình (`.json`, `.config`, `.env`…) không bao giờ được đọc.
- Chi phí của CLI hiện là "Theo gói của bạn" (`AiRuns.ConnectionKind`).
- Chỉ Desktop, kể cả sau GĐ 5 (`AiAccess.IsCliAllowed`): trên máy chủ, đó sẽ là đăng nhập của máy chủ dùng chung cho mọi người.
- Antigravity (`agy`) chưa làm: chưa thấy Google xác nhận chính thức việc cho app khác gọi bằng gói cá nhân. **Trước khi phát cho đồng nghiệp**, đọc lại điều khoản của OpenAI và Anthropic về việc app khác gọi CLI.

## Giai đoạn 4: đang có gì

- **Mục "Cho ứng dụng AI hỏi Jira (MCP)"** ở cuối tab Kết nối AI, mặc định **tắt**: bật/tắt, thêm và xóa ứng dụng, chọn được hỏi những gì, lần dùng gần nhất. Tắt "Cho phép dùng AI" thì phần này cũng dừng.
- **Sáu công cụ, tất cả chỉ đọc** (`Infrastructure/Ai/Mcp/McpTools.cs`): tìm issue bằng JQL, đọc một issue, việc của tôi, bước quy trình kế tiếp, giờ đã log trong ngày, tên trong danh mục.
- **Mỗi ứng dụng một mã truy cập**, hiện một lần, DB chỉ giữ SHA-256 (`AiMcpClients`). Xóa ứng dụng là hết quyền ngay. DB chỉ nhớ lần dùng gần nhất, công cụ gần nhất và số lượt; không nhớ câu hỏi hay câu trả lời, kể cả trong log.
- **Cửa vào** (`McpGateMiddleware`) đứng **trước** `DesktopOwnerSignInMiddleware`, vì lớp đó đăng nhập chủ máy cho mọi request. Cần mã đúng, gọi bằng tên của chính máy này, và không có `Origin`: trang web nào cũng bị từ chối.
- **Cầu nối** `ToolboxWeb.Web.exe --mcp "<thư mục dữ liệu>"` (`McpBridge`): Claude Desktop, Codex và Claude Code khởi động nó và nói chuyện qua stdin/stdout, nó chuyển tới Toolkit đang chạy. Địa chỉ đọc từ `instance.json` mỗi lần, nên cổng đổi không phải sửa cấu hình. Toolkit đang đóng thì ứng dụng vẫn nối được và được báo cần mở Toolkit.
- Câu trả lời đi qua cùng bộ che dữ liệu; dự án bị cấm không được đọc và không được liệt kê; người chỉ ghi là "me", "someone else", người báo cáo, người thực hiện.

Quyết định khi làm:

- **Khác kế hoạch, không dùng `ModelContextProtocol.AspNetCore`:** bản 1.4.2 kéo `Microsoft.Extensions.*` 10.x và dự án không build được trên .NET 9 (CS0433 ở `FileLoggerProvider`), cùng loại lỗi với SDK OpenAI mới. Phần giao thức cần cho công cụ chỉ đọc khá nhỏ nên tự viết ở `McpProtocol` (đặc tả 2025-11-25, không phiên, không SSE). Client của bản 2026-07-28 tự lùi về bản này. Khi lên .NET 10 thì xem lại.
- **Cần cầu nối** vì Claude Desktop chỉ nhận MCP trên máy dưới dạng một chương trình; kết nối dạng địa chỉ của nó đi từ máy chủ Anthropic nên không tới được máy này.
- Cầu nối chạy trước Velopack trong `Program.cs`: Velopack có thể tự cài bản cập nhật khi khởi động, và mọi thứ khác ghi ra stdout đều làm hỏng giao thức.
- Có dự án bị cấm thì tìm issue không trả tổng số, vì tổng số làm lộ có bao nhiêu issue bị cấm khớp câu hỏi. Issue được đọc lại theo mã Jira trả về: mã cũ của issue đã chuyển dự án không mở được đường vòng.
- Hết giấy phép thì MCP cũng dừng, như mọi phần AI.
- Mô tả công cụ viết tiếng Anh vì model đọc; trang có tên tiếng Việt riêng (`Ai.Mcp.Tool.*`).

### Thêm một công cụ MCP

1. `McpTools`: tên, mô tả, khuôn tham số; chữ `Ai.Mcp.Tool.<tên>` ở hai file ngôn ngữ.
2. `McpJiraTools`: đọc qua service sẵn có, kiểm `IsAllowed` trước và sau khi đọc, trả một object (`Finish` tự che mọi chữ).
3. `McpTests.Every_tool_answers_and_none_writes` có danh sách hàm được gọi. Thêm hàm mới vào đó chỉ sau khi chắc nó **không ghi**. Công cụ ghi cần chủ dự án quyết định trước.

### Thêm một tính năng dùng AI

1. `Constants/AiFeatures` (và `Selectable` nếu cho chọn kết nối riêng), chữ `Ai.Feature.<tên>`.
2. `Services/Ai/AiAnswers`: JSON schema chặt (mọi object đóng, mọi trường bắt buộc) và cách đọc câu trả lời, kèm test.
3. Service của tính năng: gọi `IAiTaskService.EnsureAllowedAsync` **trước khi** đọc dữ liệu, chuyển HTML của Jira bằng `AiRedactor.PlainText`, tạo `AiDraft` có **mã issue**, gọi `PrepareAsync`. Câu hướng dẫn ở `Ai.<Tên>.Instructions`, luôn kèm `Ai.Instructions.Data`.
4. Trang: `<partial name="_AiAssist" />` trước script của trang, `css/ai.css`, rồi một panel trong `Content/js/ai-assist.js`. Script của trang luôn hỏi `window.ToolboxAi` trước vì nơi khác không có.

### Chạy thử không tốn tiền

`Ai__UseFakeData=true` (chỉ Development, như `Jira__UseFakeData`): trả lời giả, không gọi mạng. Khóa chứa `bad-key`, `no-credit`, `offline` và model chứa `limit`, `refuse`, `slow` giả lập lỗi tương ứng (`FakeAiConnector`).

```powershell
dotnet run --project src\ToolboxWeb.Web\ToolboxWeb.Web.csproj -- --desktop --environment Development --Jira:UseFakeData=true --Ai:UseFakeData=true --Desktop:DataRoot=$env:TEMP\toolkit-ai
```

### Đã kiểm / chưa kiểm

- Đã kiểm với Jira giả và AI giả: test C# (`tests/ToolboxWeb.Tests`), gồm hai SDK thật nói chuyện với một máy chủ giả trên máy và phép kiểm 20 subtask từ đầu đến cuối; giao diện 1440/390 sáng, 1440 tối; migration `AddAi` trên DB cũ có sao lưu; bản Web và Server không có gì của AI.
- GĐ 3, đã kiểm: tiến trình thật với một CLI giả (`tests/FakeCli`): nội dung đến đủ, công cụ tắt, hủy không để lại tiến trình. **Codex 0.180 thật** với Jira giả: gửi thử, gợi ý giờ có kèm source, tóm tắt đều trả đúng khuôn (4 đến 6 giây).
- GĐ 4, đã kiểm trên Jira giả: **Codex 0.180 thật** hỏi "3 việc trễ nhất" và bước kế tiếp, trả đúng; lệnh cho Claude Code 2.1.218 thêm được và báo "Connected"; bản dựng không có cửa sổ console như bộ cài; mã sai, mã đã xóa, trang web, đang tắt, Toolkit đang đóng.
- **Chưa kiểm ở GĐ 4:** Claude Desktop thật, Jira thật, và cập nhật Toolkit bằng bộ cài trong lúc cầu nối đang chạy.
- **Chưa kiểm ở GĐ 3:** Claude Code trả lời thật (mới thử tới bước báo chưa đăng nhập); soạn log work bằng Codex thật.
- **Chưa kiểm: gọi thật tới Claude hoặc OpenAI bằng khóa API** (cần khóa của chủ dự án), chất lượng câu trả lời trên issue thật, tốc độ đọc Jira thật, và danh sách model của máy chủ tương thích thật.
- Che dữ liệu dựa trên dạng chữ quen thuộc, nên cách viết lạ có thể lọt. Vì vậy luôn có bước xem trước.
