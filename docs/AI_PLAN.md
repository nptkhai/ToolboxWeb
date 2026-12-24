# AI trong Toolkit: kế hoạch, quyết định và trạng thái

Chủ dự án duyệt ngày 24/12/2026. Làm từng giai đoạn; xong một giai đoạn thì dừng để chủ dự án xem.

## Quyết định của chủ dự án (24/12/2026)

- Nguồn AI: **API key trước**, agent CLI trên máy (codex, claude) sau.
- Chế độ: **Desktop trước, IIS sau**. Bản Web không có AI.
- Nội dung Jira được gửi ra dịch vụ AI bên ngoài, với điều kiện **che dữ liệu nhạy cảm và cho xem trước**.
- Tính năng đầu tiên: ước lượng giờ ở màn Yêu cầu, tóm tắt issue, soạn nội dung log work.

## Nguyên tắc cố định

1. **AI không ghi gì.** Kết quả chỉ vào ô nhập sau khi người dùng bấm "Dùng"; ghi Jira vẫn qua hộp thoại xác nhận sẵn có.
2. **Xem gì gửi nấy.** `AiTaskService.PrepareAsync` che và giữ nội dung ở máy chủ 10 phút (`AiPreviewStore`); `RunAsync` chỉ nhận mã bản xem trước, không nhận nội dung.
3. **Không tự chuyển dịch vụ.** Kết nối lỗi thì trang hỏi "Thử bằng …": tự chuyển nghĩa là gửi dữ liệu tới nơi người dùng chưa thấy.
4. **Chữ từ Jira là dữ liệu, không phải lệnh.** Model không được cấp công cụ; câu trả lời hiện bằng `textContent`.
5. **Không lưu nội dung gửi và nhận**, kể cả trong log. Bảng `AiRuns` chỉ có số liệu.

## Các giai đoạn

| GĐ | Việc | Trạng thái |
|---|---|---|
| 1 | Nền (DB, khóa mã hóa, che dữ liệu, bộ nối) và tab Kết nối AI | **Đã làm 24/12/2026** |
| 2 | Ước lượng giờ, tóm tắt issue, soạn log work; mỗi tính năng chọn kết nối riêng | **Đã làm 24/12/2026**, chưa gọi dịch vụ thật |
| 3 | Agent CLI trên máy: codex, claude (chỉ Desktop) | Chưa |
| 4 | Toolkit làm MCP server chỉ đọc (chỉ Desktop) | Chưa |
| 5 | Trợ lý hỏi đáp Jira, nối MCP bên ngoài, bản IIS | Chưa, chốt lại sau |

Chi tiết cho giai đoạn sau:

- **GĐ 3:** dò `codex.exe` và `claude.exe` ở các thư mục cài quen thuộc, không chỉ trong PATH; chạy bằng `ArgumentList`, nội dung qua stdin, thư mục rỗng, không cho công cụ. Không đọc hay giữ token đăng nhập của CLI. Không dùng `claude --bare` (chế độ đó bỏ qua đăng nhập gói thuê bao). Antigravity (`agy`) chưa làm: chưa thấy Google xác nhận chính thức việc cho app khác gọi bằng gói cá nhân. Đọc lại điều khoản từng hãng trước khi phát cho người khác dùng.
- **GĐ 4:** `ModelContextProtocol.AspNetCore` 1.4.2 (bản 2.x cần .NET 10). Desktop tự đăng nhập chủ máy cho mọi request, nên `/mcp` phải kiểm token và `Origin` **trước** `DesktopOwnerSignInMiddleware`.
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
- **Chưa kiểm: gọi thật tới Claude hoặc OpenAI** (cần khóa của chủ dự án), chất lượng câu trả lời trên issue thật, tốc độ đọc Jira thật, và danh sách model của máy chủ tương thích thật.
- Che dữ liệu dựa trên dạng chữ quen thuộc, nên cách viết lạ có thể lọt. Vì vậy luôn có bước xem trước.
