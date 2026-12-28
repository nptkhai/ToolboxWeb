# AI trong Toolkit: kế hoạch, quyết định và trạng thái

Chủ dự án duyệt ngày 24/12/2026. Làm từng giai đoạn; xong một giai đoạn thì dừng để chủ dự án xem.

## Quyết định của chủ dự án (24/12/2026)

- Nguồn AI: **API key trước**, agent CLI trên máy (codex, claude) sau.
- Chế độ: **Desktop trước, IIS sau** (IIS: GĐ 5b). Bản Web không có AI.
- Nội dung Jira được gửi ra dịch vụ AI bên ngoài, với điều kiện **che dữ liệu nhạy cảm và cho xem trước**.
- Tính năng đầu tiên: ước lượng giờ ở màn Yêu cầu, tóm tắt issue, soạn nội dung log work.

## Nguyên tắc cố định

1. **AI không ghi gì.** Kết quả chỉ vào ô nhập sau khi người dùng bấm "Dùng"; ghi Jira vẫn qua hộp thoại xác nhận sẵn có.
2. **Xem gì gửi nấy** (trừ MCP của GĐ 4: ứng dụng AI hỏi và nhận ngay, nên phần đó tắt mặc định và trang nói rõ). `AiTaskService.PrepareAsync` che và giữ nội dung ở máy chủ 10 phút (`AiPreviewStore`); `RunAsync` chỉ nhận mã bản xem trước, không nhận nội dung.
3. **Không tự chuyển dịch vụ.** Kết nối lỗi thì trang hỏi "Thử bằng …": tự chuyển nghĩa là gửi dữ liệu tới nơi người dùng chưa thấy.
4. **Chữ từ Jira là dữ liệu, không phải lệnh.** Model không được cấp công cụ; câu trả lời hiện bằng `textContent`.
5. **Không lưu nội dung gửi và nhận**, kể cả trong log. Bảng `AiRuns` chỉ có số liệu.

Các nguyên tắc này áp dụng cho mọi tính năng AI đi qua `IAiTaskService`. Màn **Điều phối AI** là vùng riêng, có kế hoạch và ranh giới riêng trong `docs/AI_WORK_PLAN.md`: nó đọc hồ sơ và git trên máy, ghi câu trả lời của người dùng vào hồ sơ, nghe Claude Code báo việc đang làm, và từ giai đoạn 3 chạy Claude Code với quyền sửa mã nguồn trong phạm vi người dùng đã duyệt.

## Các giai đoạn

| GĐ | Việc | Trạng thái |
|---|---|---|
| 1 | Nền (DB, khóa mã hóa, che dữ liệu, bộ nối) và tab Kết nối AI | **Đã làm 24/12/2026** |
| 2 | Ước lượng giờ, tóm tắt issue, soạn log work; mỗi tính năng chọn kết nối riêng | **Đã làm 24/12/2026**, chưa gọi dịch vụ thật |
| 3 | Agent CLI trên máy: codex, claude (chỉ Desktop); đọc source khi gợi ý giờ | **Đã làm 24/12/2026**; Codex đã gọi thật, Claude Code chưa (chưa đăng nhập) |
| 4 | Toolkit làm MCP server chỉ đọc (chỉ Desktop) | **Đã làm 24/12/2026**; Codex đã hỏi thật trên Jira giả, Claude Desktop chưa thử |
| 5a | Trợ lý hỏi đáp Jira (chỉ Desktop) | **Đã làm 24/12/2026**; Codex đã trả lời thật trên Jira giả |
| 5b | Bản IIS: chỉ khóa API, danh sách tài khoản được phép | **Đã làm 24/12/2026**, tắt mặc định; chưa publish lên IIS |
| 5c | Nối MCP bên ngoài | Chưa, chốt lại sau |

Chi tiết cho giai đoạn sau:

- **GĐ 5c, nối MCP bên ngoài:** mở thêm đường dữ liệu ra ngoài, nên chờ dùng trợ lý một thời gian rồi chốt.

## Giai đoạn 1: đang có gì

- **Tab "Kết nối AI"** ở `/catalogs.html`, cạnh Thiết lập. Chỉ hiện khi `AiAccess.IsAllowed` (Desktop, và tài khoản được phép trên IIS từ GĐ 5b); nơi khác `/Ai/*` trả 404.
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
- Chỉ Desktop, kể cả sau GĐ 5 (`AiAccess.IsLocalAllowed`): trên máy chủ, đó sẽ là đăng nhập của máy chủ dùng chung cho mọi người.
- Antigravity (`agy`) chưa làm: chưa thấy Google xác nhận chính thức việc cho app khác gọi bằng gói cá nhân. **Trước khi phát cho đồng nghiệp**, đọc lại điều khoản của OpenAI và Anthropic về việc app khác gọi CLI.

## Giai đoạn 4: đang có gì

- **Mục "Cho ứng dụng AI hỏi Jira (MCP)"** ở cuối tab Kết nối AI, mặc định **tắt**: bật/tắt, thêm và xóa ứng dụng, chọn được hỏi những gì, lần dùng gần nhất. Tắt "Cho phép dùng AI" thì phần này cũng dừng.
- **Sáu công cụ, tất cả chỉ đọc** (`Infrastructure/Ai/Mcp/McpTools.cs`): tìm issue bằng JQL, đọc một issue, việc của tôi, bước quy trình kế tiếp, giờ đã log trong ngày, tên trong danh mục.
- **Mỗi ứng dụng một mã truy cập**, hiện một lần, DB chỉ giữ SHA-256 (`AiMcpClients`). Xóa ứng dụng là hết quyền ngay. DB chỉ nhớ lần dùng gần nhất, công cụ gần nhất và số lượt; không nhớ câu hỏi hay câu trả lời, kể cả trong log.
- **Cửa vào** (`McpGateMiddleware`) đứng **trước** `DesktopOwnerSignInMiddleware`, vì lớp đó đăng nhập chủ máy cho mọi request. Cần mã đúng, gọi bằng tên của chính máy này, và không có `Origin`: trang web nào cũng bị từ chối.
- **Cầu nối** `ToolboxWeb.Web.exe --mcp "<thư mục dữ liệu>"` (`McpBridge`): Claude Desktop, Codex và Claude Code khởi động nó và nói chuyện qua stdin/stdout, nó chuyển tới Toolkit đang chạy. Địa chỉ đọc từ `instance.json` mỗi lần, nên cổng đổi không phải sửa cấu hình. Toolkit đang đóng thì ứng dụng vẫn nối được và được báo cần mở Toolkit.
- Câu trả lời đi qua cùng bộ che dữ liệu; dự án bị cấm không được đọc và không được liệt kê; người chỉ ghi là "me", "someone else", người báo cáo, người thực hiện.

Quyết định khi làm:

- **Khác kế hoạch, không dùng `ModelContextProtocol.AspNetCore`:** bản 1.4.2 kéo `Microsoft.Extensions.*` 10.x và dự án không build được trên .NET 9 (CS0433 ở `FileLoggerProvider`), cùng loại lỗi với SDK OpenAI mới. Phần giao thức cần cho công cụ chỉ đọc khá nhỏ nên tự viết ở `McpProtocol` (đặc tả 2025-11-25, không phiên, không SSE). Client của bản 2026-07-28 tự lùi về bản này. Dự án đã lên .NET 10 nên gói đó có thể dùng được, nhưng phần tự viết đang đủ dùng nên giữ nguyên.
- **Cần cầu nối** vì Claude Desktop chỉ nhận MCP trên máy dưới dạng một chương trình; kết nối dạng địa chỉ của nó đi từ máy chủ Anthropic nên không tới được máy này.
- Cầu nối chạy trước Velopack trong `Program.cs`: Velopack có thể tự cài bản cập nhật khi khởi động, và mọi thứ khác ghi ra stdout đều làm hỏng giao thức.
- Có dự án bị cấm thì tìm issue không trả tổng số, vì tổng số làm lộ có bao nhiêu issue bị cấm khớp câu hỏi. Issue được đọc lại theo mã Jira trả về: mã cũ của issue đã chuyển dự án không mở được đường vòng.
- Hết giấy phép thì MCP cũng dừng, như mọi phần AI.
- Mô tả công cụ viết tiếng Anh vì model đọc; trang có tên tiếng Việt riêng (`Ai.Mcp.Tool.*`).

## Giai đoạn 5a: đang có gì

- **Màn "Trợ lý Jira"** (`/assistant.html`, nhóm Jira, phím G rồi I): hỏi bằng tiếng Việt, AI trả lời từ dữ liệu đọc trên Jira, mã issue thành liên kết.
- **Mặc định duyệt từng bước:** bấm Hỏi là gửi câu hỏi; Toolkit đọc Jira xong thì hiện đúng nội dung sẽ gửi và chờ bấm. Công tắc "Tự gửi các bước sau" để trợ lý tự đi tiếp; từng bước vẫn xem lại được.
- **AI vẫn không có công cụ.** Mỗi lượt model trả một khuôn cố định (`AiAnswers.AssistantSchema`): hoặc `reads` (muốn đọc gì), hoặc `answer`. Toolkit tự đọc bằng `JiraReadTools`, phần dùng chung với MCP, rồi hỏi tiếp. Nhờ vậy khóa API, Codex và Claude Code đi cùng một đường.
- Tối đa 6 lượt gửi cho một câu, 3 mục đọc mỗi lượt. Mỗi lượt tính vào giới hạn lượt mỗi ngày.
- **Cuộc hỏi chỉ nằm trong bộ nhớ** (`AiAssistantStore`), hết sau 2 giờ không dùng hoặc khi đóng Toolkit. Câu hỏi sau biết câu hỏi và câu trả lời trước, không biết dữ liệu đã đọc cho câu trước.

Quyết định khi làm (chủ dự án bảo làm tiếp mà chưa chọn, nên lấy hướng giữ quyết định cũ):

- Làm trợ lý trước vì không đụng máy chủ; IIS và MCP bên ngoài để sau.
- Mặc định duyệt từng bước, đúng nguyên tắc 2; tự gửi là lựa chọn của người dùng (`AiRules.AssistantAuto`).
- Mã issue trong câu trả lời mà không có trong câu hỏi hay dữ liệu đã đọc thì không thành liên kết, và trang cảnh báo.
- Đổi danh sách dự án bị cấm giữa chừng thì cuộc hỏi kết thúc, vì dữ liệu đã đọc có thể thuộc dự án vừa cấm.
- Codex có lúc định gọi công cụ thật khi câu hướng dẫn gọi các mục đọc là "công cụ". Toolkit dừng lại đúng như thiết kế (`CliToolUse`); câu hướng dẫn đã nói rõ là không có công cụ. Sửa câu này thì phải thử lại nhiều lượt với Codex.

## Giai đoạn 5b: đang có gì

- **AI trên bản IIS**, tắt mặc định: chỉ tài khoản Jira trong `Ai:AllowedJiraUsers` mới thấy tab Kết nối AI, Trợ lý Jira và các nút AI. `AiAccess` hỏi lại ở mỗi request. Cách bật: `docs/DEPLOYMENT_MODEL.md`.
- **Chỉ khóa API của từng người:** Claude, OpenAI, và máy chủ tương thích có trong `Ai:AllowedServers`. Địa chỉ được kiểm lúc lưu và lần nữa lúc gửi.
- **Những gì thuộc về máy chạy Toolkit thì đóng** (`AiAccess.IsLocalAllowed`, `[AiLocalOnly]`): chương trình AI, đọc source, hộp chọn thư mục, MCP. Quy tắc đã lưu trong DB về các phần này cũng bị bỏ qua (`AiConnectionService.Clean`).
- **Không nhận khóa API qua HTTP** từ máy khác, trừ khi bật `Ai:AllowHttp`.

### Thêm một công cụ MCP

1. `McpTools`: tên, mô tả, khuôn tham số (trợ lý cũng dùng danh sách này: tham số mới thì thêm vào `AiAnswers.AssistantSchema`); chữ `Ai.Mcp.Tool.<tên>` ở hai file ngôn ngữ.
2. `JiraReadTools`: đọc qua service sẵn có, kiểm `IsAllowed` trước và sau khi đọc, trả một object (`Finish` tự che mọi chữ).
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
- GĐ 5a, đã kiểm trên Jira giả: **Codex 0.180 thật** (gpt-6-luna) trả lời 12/12 lượt đúng khuôn với câu hướng dẫn hiện tại, mỗi câu khoảng 10 đến 17 giây; hỏi tiếp theo ngữ cảnh và từ chối đổi trạng thái đều đúng. Bản Server và Web trả 404. Câu hỏi, dữ liệu đọc và câu trả lời không có trong DB hay log.
- GĐ 5b, đã kiểm với bản Server thật trên máy này, Jira giả và AI giả: tài khoản trong danh sách, ngoài danh sách, cấu hình mặc định, bản Web, trang mở qua HTTP từ địa chỉ khác (giả lập). Khóa không có trong DB dạng đọc được hay trong log.
- **Chưa kiểm ở GĐ 5b:** chạy trên IIS thật, gọi dịch vụ thật bằng khóa thật từ máy chủ, nhiều người dùng cùng lúc.
- **Phần đọc của MCP và trợ lý, đã kiểm trên Jira thật ngày 25/12/2026** (chỉ đọc, không gọi AI nào, câu trả lời của AI là kịch bản viết sẵn): cả sáu công cụ; 37 issue có tiêu đề, trạng thái, hạn, ước lượng và giờ đã log khớp với Jira; giờ đã log của 6 ngày khớp với cách cộng tay. Đọc một issue khoảng 0,1 giây, tìm 0,1 đến 2,2 giây, việc của tôi 1 đến 4 giây. Đã sửa:
  - Tên sai trong JQL từng cho kết quả rỗng hoặc bỏ mất điều kiện mà không báo. Câu tìm của AI nay gửi chế độ kiểm chặt (`strict`), Jira nói rõ tên nào sai để AI sửa.
  - Kết quả dài từng bị cắt ngang ở trợ lý nên mất cả danh sách cuối. Nay danh sách dài nhất bớt dòng và ghi `more` (`JiraReadTools.FinishList`); việc đã xong xếp mới nhất trước.
  - Người được nhắc bằng @ trong mô tả và bình luận từng hiện tên thật; nay ghi theo vai. Tên gõ tay như chữ thường thì vẫn còn.
  - Ảnh nay để lại dấu "[ảnh]", nên yêu cầu chỉ có ảnh không còn bị coi là trống.
- **Chưa kiểm ở GĐ 5a:** AI thật trên Jira thật (câu JQL AI tự viết, chất lượng câu trả lời), Claude Code và khóa API thật.
- **Chưa kiểm ở GĐ 4:** Claude Desktop thật, ứng dụng AI thật hỏi Jira thật, và cập nhật Toolkit bằng bộ cài trong lúc cầu nối đang chạy.
- **Chưa kiểm ở GĐ 3:** Claude Code trả lời thật (mới thử tới bước báo chưa đăng nhập); soạn log work bằng Codex thật.
- **Chưa kiểm: gọi thật tới Claude hoặc OpenAI bằng khóa API** (cần khóa của chủ dự án), chất lượng câu trả lời trên issue thật, tốc độ đọc Jira thật, và danh sách model của máy chủ tương thích thật.
- Che dữ liệu dựa trên dạng chữ quen thuộc, nên cách viết lạ có thể lọt. Vì vậy luôn có bước xem trước.
