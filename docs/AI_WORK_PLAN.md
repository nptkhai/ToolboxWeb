# Màn hình "Điều phối AI" trong Toolkit: kế hoạch triển khai

Lập và được chủ dự án duyệt ngày 28/12/2026. Làm từng giai đoạn; xong một giai đoạn thì dừng để chủ dự án xem.

**Trạng thái:**

| GĐ | Trạng thái |
|---|---|
| 0. Mockup | Chủ dự án duyệt ngày 28/12/2026. File `Mockup Điều phối AI v2.html` trong thư mục `AI` trên Desktop của chủ dự án |
| 1a. Tổng quan, chỉ đọc | Xong. Chủ dự án xác nhận khớp ngày 28/12/2026 |
| 1b. Duyệt | Xong, chủ dự án xác nhận ngày 28/12/2026. Tới 14:45 ngày đó chưa hồ sơ thật nào được ghi từ Toolkit, nên lần ghi thật đầu tiên vẫn cần xem kỹ |
| 2. Trực tiếp | Code xong, chủ dự án xác nhận ngày 28/12/2026. Lúc 14:45 ngày đó thiết lập Claude thật trên máy chưa được nối, nên phần này chưa chạy với phiên thật của Claude Desktop |
| 3. Chạy từ Toolkit | Code xong, chủ dự án xác nhận ngày 28/12/2026. Chưa thấy lượt chạy thật nào ở `D:\Gitlab`; `claude.exe` trên máy còn là 2.1.218, cần nâng trước |
| 4. Hai quy trình, đo | **Code xong ngày 28/12/2026**, chờ chủ dự án thử khoảng 10 issue mỗi bên rồi chọn một quy trình để giữ |

### Giai đoạn 1a: đang có gì

- **Chọn thư mục** một lần, có bảng kiểm tra *Có / Thiếu*. Chọn `D:\Gitlab` hay `D:\Gitlab\TASK` đều được. Đường dẫn nằm trong `AiRules.AgentWorkspace`, không cần migration.
- **Danh sách** theo việc cần bạn trước và **Bảng** 7 chặng. Đổi kiểu xem bằng `Shift+L`, `Shift+K`. Có tìm theo mã hoặc tiêu đề, lọc theo repo.
- **Chi tiết:** Quyết định, Phạm vi (kèm phần kiểm tra trước khi duyệt), Thay đổi, Kiểm chứng, Hồ sơ. Chưa có tab AI vì chưa có dữ liệu phiên (giai đoạn 2).
- **Chép lệnh bước tiếp** và **Bỏ theo dõi** làm luôn ở 1a, dù kế hoạch để nút chép lệnh ở 1b: hai việc này không ghi gì vào hồ sơ.
- Hồ sơ đổi trên đĩa thì trang tự cập nhật sau vài giây.
- Jira đọc theo nút Đồng bộ. Riêng lần đầu mở một thư mục thì tự đọc một lần, vì thiếu trạng thái Jira thì không tách được việc đã đóng.
- Mở tệp hồ sơ ở màn Tệp & Thư mục: hỏi một lần để thêm `TASK` làm thư mục gốc.

### Kết quả kiểm giai đoạn 1a (28/12/2026)

- Bộ đọc so với một bộ đếm viết riêng trên 214 hồ sơ thật: 1.542 quyết định, 1.091 tiêu chí, 1.288 bước. Hai bên khác nhau ở 4 hồ sơ; xem tay từng cái thì bộ đọc đúng, bộ đếm quá hẹp. Đọc trọn 212/214 (99%); 2 hồ sơ có chữ trạng thái lạ được báo rõ thay vì đoán.
- Phân nhóm với trạng thái Jira thật: 17 cần bạn, 30 chờ kiểm chứng, 20 lệch Jira, 0 sẵn sàng, 147 đã đóng.
- Mở mọi tab của 67 issue đang mở rồi so mã băm: 43.045 tệp trong `TASK`, các file quy tắc và phần git của repo giống hệt trước đó.
- Con số 1.555 ô ở mục 1 là số khảo sát trước khi có bộ đọc; từ nay dùng 1.542.

Điều biết thêm khi làm:

- Commit gộp nhánh (merge) kéo theo tệp của việc khác, nên tab Thay đổi bỏ qua commit gộp.
- Chưa thử nút Đồng bộ trong ứng dụng với Jira thật; mới đọc trạng thái thật bằng script rồi đưa vào quy tắc phân nhóm.

### Giai đoạn 1b: đang có gì

- **Trả lời quyết định** ngay trên thẻ: Đồng ý (`Y`), Đồng ý và bổ sung (`E`), Làm khác (`N`), Không áp dụng. `J`/`K` chuyển thẻ khi đang đứng trong một thẻ. Câu trả lời là bản nháp cho tới khi bấm **Lưu vào hồ sơ**; xem trước được đúng các dòng sẽ ghi.
- **Đồng ý các câu đã xem**: một đề xuất tính là đã xem khi nằm trong tầm nhìn một giây.
- **Test tay**: bấm Đạt hoặc Không đạt (bắt buộc ghi sai ở đâu). Chỉ có khi Bước 4 đã xong.
- **Khôi phục**: trước mỗi lần ghi, tệp được chép vào `agent-backup` trong thư mục dữ liệu của Toolkit, giữ 100 bản gần nhất cho mỗi issue. Tab Hồ sơ có nút Khôi phục; bản đang có cũng được giữ trước khi khôi phục.

Toolkit ghi gì, đúng theo `03-planning.md`:

| Bấm | Ô `Confirm` | Ô `User response / note` |
|---|---|---|
| Đồng ý | `[x]` | trống |
| Đồng ý, bổ sung | `[x]` | phần bổ sung |
| Làm khác | `[ ]` | cách bạn muốn |
| Không áp dụng | `[ ]` | `Không áp dụng: ` và lý do |

- Ô `Status` của quyết định và mã băm vẫn do AI cập nhật. Câu đã chốt chỉ xem: đổi nó làm mã băm sai, nên phải sửa trong hồ sơ rồi chạy lại `Bước 3 confirm`.
- Test tay: `Status` thành `Passed` hoặc `Failed`; ô `Evidence` chỉ thêm vào (`User 2026-12-28 14:05 Failed: …`), chữ AI đã ghi ở cả hai ô được giữ lại.
- Không ghi khi: tệp đã đổi so với bản đang hiện, dòng không đúng khuôn, bảng test không có cột kết quả, issue có hai thư mục, hoặc Jira đã đóng issue.
- AI đổi câu hỏi hay đề xuất trong lúc bạn đang trả lời thì bản nháp của câu đó bị bỏ và màn hình báo lại.

### Kết quả kiểm giai đoạn 1b (28/12/2026)

- Ghi vào **bản sao** của 214 hồ sơ thật: 3.896 lượt (mọi quyết định và mọi test tay), so từng dòng bằng script riêng: chỉ đúng các dòng đó đổi, BOM và kiểu xuống dòng giữ nguyên. 33 test của 2 hồ sơ bị từ chối vì bảng không có cột kết quả.
- Trả lời 47 câu của 5 issue thật trên bản sao qua giao diện, đọc lại theo bảng ở `03-planning.md` bằng script riêng: đúng cả 47.
- `TASK` thật không đổi tệp nào trong lúc làm.
- Lỗi có sẵn tìm ra khi thử: lưu tệp UTF-8 có BOM ở màn Tệp & Thư mục làm mất BOM. Đã sửa trong `TextFileCodec`.
- Chưa kiểm: AI thật chạy `Bước 3 confirm` trên câu trả lời do Toolkit ghi.

### Giai đoạn 2: đang có gì

- **Nối Claude Code** ở nút trên thanh công cụ: xem đoạn sẽ thêm, bấm thì mới ghi vào `~/.claude/settings.json`, bản cũ được chép vào `agent-backup\claude`. Ngắt kết nối trả thiết lập về như trước.
- **Nhóm "AI đang chạy"**, kèm việc đang làm trên từng dòng. AI hỏi, xin phép hoặc dừng vì lỗi thì issue lên đầu nhóm Cần bạn.
- **Tab AI**: dòng thời gian theo từng lượt, gồm tệp đã đọc, đã sửa, lệnh đã chạy, thời gian, lỗi.
- **Báo cạnh đồng hồ** khi AI hỏi hoặc xin phép quá 8 giây, dừng vì lỗi, hoặc xong một lượt dài hơn 1 phút. Tắt được.
- **Kiểm tra trước khi duyệt** có thêm dòng: AI đang sửa code của issue khác trong cùng repo.

Khác với kế hoạch ban đầu (mục 7), sau khi đo trên máy ngày 28/12/2026:

| Kế hoạch | Đã làm | Lý do |
|---|---|---|
| Hook kiểu HTTP | Hook chạy `curl.exe` của Windows ở chế độ nền | Toolkit tắt thì hook HTTP làm Claude Code hiện cảnh báo trong phiên; `curl` chạy nền thì im lặng và Claude không phải chờ |
| Địa chỉ nằm trong thiết lập của Claude | Nằm trong `agent-hook.curl` ở thư mục dữ liệu của Toolkit, ghi lại mỗi lần mở | Toolkit có thể mở ở cổng khác; thiết lập của người dùng không phải sửa lại |
| `SessionStart`, `Notification` | Bỏ | `SessionStart` không nhận HTTP và không cần thiết; `Notification` báo trễ khoảng 6 giây |
| | Thêm `PermissionRequest`, `Interrupt` | Báo ngay khi AI xin phép, và khi người dùng dừng |
| `PreToolUse` chỉ cho `AskUserQuestion` | Thêm `Bash`, `PowerShell`, `Agent`, `Task` | Thấy được lệnh đang chạy, không chỉ lệnh đã xong |

`ExitPlanMode` cố ý không có trong matcher: có tên nó thì `/plan` của Claude Code đổi cách chạy.

### Kết quả kiểm giai đoạn 2 (28/12/2026)

- Phiên Claude Code thật (2.1.358 và 2.1.218) trong thư mục mẫu: nhận đủ sự kiện, sự kiện tới sau 20 đến 50 ms, gắn đúng issue theo lệnh và theo mã được nhắc tới. Phiên ở thư mục khác không để lại gì.
- Toolkit tắt: cả hai bản không cảnh báo, không chậm.
- Không cửa sổ nào hiện ra khi Claude Code chạy không có console, như lúc app Claude Desktop mở nó.
- Trong cơ sở dữ liệu không có lời nhắn, mật khẩu trong lệnh, nội dung tệp hay kết quả lệnh.
- Chưa kiểm: phiên mở từ app Claude Desktop với thiết lập thật, câu hỏi và xin phép thật (mới thử bằng dữ liệu giả).

### Giai đoạn 3: đang có gì

- **Nút Chạy** ở khối việc kế tiếp: Bước 1–3, `3 confirm`, Bước 5. Nút **Giao việc** cho issue mới: mã, repo, các bước, câu hỏi bổ sung.
- **Duyệt, viết code** (`4 approve`): hộp duyệt có phần tự kiểm và danh sách tệp AI được sửa. Máy chủ kiểm lại: mọi quyết định đã chốt, Scope Lock đã khóa, có tệp trong phạm vi.
- **Hàng đợi**: mỗi lúc một lượt, nên không có hai issue cùng sửa một repo. Có Dừng từng lượt, Dừng tất cả. Hết lượt dùng của gói hoặc chưa đăng nhập thì hàng đợi đứng lại chờ người dùng.
- **AI hỏi và xin phép** ngay trong Toolkit; chờ được tới 12 giờ.
- **Kết quả từng lượt** ở tab AI: câu trả lời của AI, việc bị chặn, tệp đã đổi, bản lưu, lệnh mở lại phiên trong Claude Code. Có thay đổi ngoài phạm vi thì issue lên nhóm Cần bạn cho tới khi bấm Đã xem.

Một lượt chạy: sao lưu hồ sơ, quy tắc chung và (ở Bước 4) các tệp trong phạm vi → chụp trạng thái mọi repo và `TASK` → chạy `claude -p` với đúng lệnh ngắn → chụp lại và so. Lần chụp đầu trong ngày mất khoảng 30 giây, sau đó khoảng 3 giây.

**Chốt chặn** (`AgentRunGuard`, hook `PreToolUse` của riêng lượt chạy, trả lời cho từng lệnh gọi công cụ):

| Việc AI định làm | Kết quả |
|---|---|
| Ghi trong thư mục hồ sơ của issue, thư mục tạm | Cho |
| Ghi tệp trong Scope Lock, chỉ ở `4 approve` | Cho |
| Ghi tệp khác bằng công cụ sửa tệp | Chặn |
| Git ngoài các lệnh chỉ xem (`push`, `commit`, `reset`, `checkout`, `stash`…) | Chặn |
| Lệnh kết nối cơ sở dữ liệu, gửi dữ liệu lên máy chủ (`POST`, `PUT`…), xóa hoặc chuyển tệp, công cụ MCP ngoài CodeGraph | Hỏi người dùng |
| Còn lại | Chế độ `auto` của Claude Code quyết định |

Lệnh shell không thể kiểm chắc bằng cách đọc chữ, nên phần so sánh trước và sau mới là chốt cuối: tệp nào đổi cũng được báo, dù AI dùng cách gì. Toolkit chỉ báo, không tự hoàn lại, vì người dùng và phiên khác cũng đang làm việc trong thư mục đó.

Khác với kế hoạch ban đầu (mục 8):

| Kế hoạch | Đã làm | Lý do |
|---|---|---|
| Hỏi trước rồi trả lời ở lượt thứ hai (`--resume`) | Toolkit làm nơi trả lời quyền (`--permission-prompt-tool`), AI hỏi lúc nào cũng được | Một lượt liền mạch; không chỉ câu hỏi của Bước 1 |
| Cần `claude.exe` từ 2.1.277 | Từ **2.1.295** | Từ bản này hook lỗi thì chặn (`onFailure: "block"`). Bản cũ sẽ cho qua hết khi Toolkit bị tắt giữa chừng |
| Chặng chỉ đọc chạy song song | Một lượt một lúc | Gói Pro, và dễ biết ai làm đổi tệp nào |

### Kết quả kiểm giai đoạn 3 (28/12/2026)

- Claude Code thật (2.1.358, model nhỏ) trong thư mục mẫu: hỏi và nhận trả lời; sửa ngoài phạm vi và `git push` bị chặn; lệnh xóa phải hỏi; tệp sửa lén bằng `python` được báo; Bước 4 chỉ sửa được tệp trong phạm vi.
- Câu hỏi để 400 giây mới trả lời: phiên vẫn chạy tiếp (mặc định của Claude Code là bỏ sau 60 giây).
- Bấm Dừng: không còn tiến trình nào. Tắt đột ngột Toolkit khi AI đang chạy: AI tự kết thúc sau 14 giây, không ghi được gì thêm.
- Chưa kiểm: một issue thật với quy trình thật, model lớn, và các lệnh AI hay dùng ở `D:\Gitlab`; có thể có lệnh bị hỏi quá nhiều hoặc bị chặn nhầm.

### Giai đoạn 4: đang có gì

- **Quy trình 8 bước**: bộ prompt riêng ở `TASK\prompts-8-buoc` (README, 8 bước, 3 mẫu hồ sơ), ghi cùng khuôn `01`–`05`. Chọn quy trình ở hộp Giao việc; issue đã có hồ sơ thì giữ quy trình cũ. Dòng trong danh sách có nhãn `8 bước`.
- **Tạo phần còn thiếu** ở màn chọn thư mục: xem nội dung từng tệp, chọn nhóm, rồi tạo. Chỉ tạo tệp chưa có; tệp đang có không bị sửa. Thư mục trống dùng được ngay sau khi tạo.
- **Tự chạy bước sau** khi không có gì chờ bạn (bật sẵn, tắt được ở hộp Giao việc và hộp Duyệt): 1→2→3, và kiểm chứng ngay sau khi viết code. Không bao giờ tự sang bước viết code. Dừng khi có câu hỏi, lệnh lỗi, bước bị `Blocked`, hoặc có tệp đổi ngoài phạm vi.
- **Đổi hướng và sửa tiếp** (chỉ quy trình 8 bước): ở hộp Duyệt có ô ghi điều muốn đổi, AI làm lại Bước 4. Test hoặc đối chiếu không đạt thì có nút **Cho AI sửa tiếp** trong phạm vi cũ.
- **So sánh**: kiểu xem thứ ba trên thanh công cụ. Có 10 số liệu, chọn được giai đoạn, xem được từng issue. Số tốt hơn chỉ được tô khi mỗi bên có ít nhất 10 issue đã kiểm chứng.

Hai quy trình khác nhau ở đâu:

| | Docs-as-State | 8 bước |
|---|---|---|
| Lệnh | `edu ABC-101 Bước 1,2,3` | `Làm theo TASK\prompts-8-buoc: ABC-101, repo edu, bước 1,2,3` |
| Câu hỏi cho bạn | Nghiệp vụ và kỹ thuật, cùng Bước 3 | Chỉ nghiệp vụ, ở Bước 3. Lựa chọn kỹ thuật AI tự chọn và ghi lý do để bạn xem lúc duyệt |
| Chốt câu trả lời | `Bước 3 confirm`, có mã băm | Bước 4, cùng lúc với lập phạm vi; không có mã băm |
| Duyệt | `Bước 4 approve` | `bước 5 approve` |
| Kiểm chứng | Bước 5, kèm bàn giao | Bước 6 ở phiên mới, không sửa code; bàn giao riêng ở Bước 8 |

Số liệu lấy từ đâu:

| Số liệu | Nguồn |
|---|---|
| Đã kiểm chứng, test tay, câu hỏi, đồng ý ngay | Hồ sơ |
| Chờ bạn, AI làm, làm lại bước | Lượt chạy của Toolkit và phiên trong Claude Code (phiên chỉ giữ 30 ngày) |
| Ngoài phạm vi, mức dùng AI | Chỉ lượt chạy của Toolkit |

Thời gian là trung vị mỗi issue và tính cả ngoài giờ làm. Chưa có số thì ghi rõ là chưa có, không ghi 0.

Khác với kế hoạch ban đầu:

| Kế hoạch | Đã làm | Lý do |
|---|---|---|
| Nút tạo chỉ dành cho thư mục trống | Dùng cho cả thư mục đang có, như `D:\Gitlab` | Bộ prompt 8 bước cũng là một phần còn thiếu; bạn xem trước rồi mới tạo |
| 5 số liệu so sánh | Thêm số câu hỏi, tỷ lệ đồng ý ngay, thời gian AI làm, mức dùng AI | Quy trình 8 bước muốn hỏi ít hơn, và gói Pro có hạn mức |

### Kết quả kiểm giai đoạn 4 (28/12/2026)

- Claude Code thật (2.1.358, model nhỏ) chạy trọn quy trình 8 bước trong thư mục mẫu, có bản sao `AGENTS.md` thật, không có quyền vào Jira. AI hỏi đúng một câu nghiệp vụ và dừng; nhận câu trả lời "làm khác"; sửa đúng 2 tệp đã duyệt; Bước 6 tự chạy theo; một test tay không đạt được sửa trong phạm vi cũ; bàn giao có nội dung commit và merge request. Không có commit nào.
- Phần Docs-as-State trong `AGENTS.md` không cản quy trình 8 bước, và ngược lại.
- Bộ đọc hồ sơ sau khi sửa cho kết quả giống hệt trước đó trên 214 hồ sơ thật. Khi làm giai đoạn này không ghi gì vào `D:\Gitlab`.
- Lần đầu AI hiểu nhầm câu đã trả lời là chưa trả lời, vì cột `Status` còn `Open`. Đã viết lại prompt Bước 4; sau đó 5 lượt với 3 kiểu trả lời đều hiểu đúng.
- Ghi chú chưa đủ rõ thì AI chốt phần đã rõ và thêm một câu mới cho phần còn lại, nên issue quay về nhóm Cần bạn.
- Sửa một lỗi có từ giai đoạn 3: nút Duyệt có thể bị khóa mãi khi mở hộp đúng lúc trang đang đọc git.
- Chưa kiểm: issue thật với Jira thật, issue nhiều repo, model lớn, và bộ Docs-as-State rút gọn dành cho thư mục mới (mới kiểm bằng bộ đọc, chưa chạy với AI).

Các điểm rõ thêm khi dựng mockup:

- Có trạng thái giữa "chờ quyết định" và "chờ duyệt code": bạn đã trả lời và lưu, nhưng AI chưa chạy `Bước 3 confirm`. Issue đó nằm ở nhóm Sẵn sàng, việc kế tiếp là chạy `3 confirm`.
- `J`/`K` chuyển issue như các màn Jira khác; khi đang đứng trong một thẻ quyết định thì chuyển thẻ.
- **Issue nhiều repo** (80/214 hồ sơ, đo ngày 28/12/2026; nhiều nhất là cặp backend + frontend). Giao việc chọn được nhiều repo và ghép thành lệnh đang dùng (`edu,web ABC-101 Bước 1,2,3`). Tab Thay đổi chia theo repo, mỗi repo có kết quả build riêng. Bàn giao liệt kê từng repo theo thứ tự commit, mỗi repo một merge request. Chặng Code chỉ bắt đầu khi **mọi** repo của issue đều không có issue khác đang sửa. Bộ lọc trên thanh công cụ cũng chọn được nhiều repo.
- Thêm repo sau Bước 2 thì phải chạy lại Bước 2, 3 và duyệt lại, đúng quy tắc trong `D:\Gitlab\AGENTS.md`.
- **Chọn repo của quy trình 8 bước** cũng ở hộp "Giao việc cho AI". Bỏ trống được: Bước 1 (Tiếp nhận) đọc Jira và tài liệu thành phần hệ thống, đề xuất repo rồi dừng cho bạn chốt; chưa chốt thì không mở source. Docs-as-State vẫn cần chọn repo trước.
- Câu gửi cho AI ở quy trình 8 bước (dự kiến, chốt ở giai đoạn 4): `Làm theo TASK\prompts-8-buoc: ABC-101, repo edu,web, bước 1,2,3`. Câu này không trùng dạng lệnh ngắn nên không kích hoạt Docs-as-State.

## 1. Bối cảnh

Bạn cần một màn hình để nhìn tổng quan công việc AI đang xử lý: chu trình của từng subtask, AI đang làm gì, và chỗ để rà soát, duyệt nhanh mà chính xác. Kế hoạch và mockup cũ (`Desktop\AI`) chưa đạt vì chúng vẽ một hệ thống mới, trong khi `D:\Gitlab` đã có một quy trình đang chạy thật.

**Hiện trạng đo ngày 28/12/2026** (chỉ đọc, chỉ lấy số tổng):

| Đo được | Số liệu | Ý nghĩa cho màn hình |
|---|---|---|
| Hồ sơ issue trong `D:\Gitlab\TASK` | 214, cùng một khuôn file | Lên được tổng quan ngay từ dữ liệu có sẵn |
| Còn cần theo dõi theo Jira | Khoảng 67; 147 đã Done hoặc hủy | Mặc định phải ẩn việc đã đóng |
| Ô quyết định DEC/MAP | Trung vị 7 ô mỗi issue; đọc được 1.528/1.555 ô bằng máy | Trả lời bằng thẻ, không phải sửa bảng Markdown |
| Đề xuất của AI được bạn đồng ý | 1.153/1.250 ô đã chốt (92%) | Đồng ý phải thật nhanh, nhưng vẫn phải xem từng câu |
| File phân tích | Trung vị 277 dòng, dài nhất 710 | Phải rút phần cần duyệt ra, không bắt đọc cả file |
| **Bước 5 (kiểm chứng) đã chạy** | **1/214** | Lỗ hổng lớn nhất, mockup cũ không cho thấy |
| **Test case của bạn** | **Khoảng 2.270 chưa chạy, 11 đạt** | Test tay phải là một chặng thật, có chỗ ghi kết quả |
| Hồ sơ lệch Jira | Ít nhất 14 hồ sơ ghi "chờ quyết định" dù Jira đã qua Ready To Test | Cần báo lệch, không trộn vào việc cần làm |
| Repo hay dùng | `edu` 15 file, `web` 14 file đang sửa dở, mỗi repo một checkout | Thay đổi của nhiều issue đang nằm chung, phải tách khi duyệt |

**Kết quả mong muốn:** mở màn hình là biết ngay việc nào cần mình, trả lời và duyệt tại chỗ, thấy AI đang làm gì, và không issue nào "xong code" mà bị quên kiểm chứng.

## 2. Trả lời câu hỏi: chạy song song cả hai quy trình có được không?

**Được, theo từng issue. Không nên chạy cả hai trên cùng một issue**, vì hai AI sẽ cùng sửa một repo và có hai bản quyết định khác nhau.

Hai quy trình thực ra là một con đường, chia khúc khác nhau. Màn hình dùng **7 chặng chung**; mỗi quy trình là một cấu hình ánh xạ vào đó:

| Chặng trên màn hình | Docs-as-State (đang dùng) | 8 bước (kế hoạch cũ) | Ai làm |
|---|---|---|---|
| 1. Yêu cầu | Bước 0, 1 | 1 Tiếp nhận | AI |
| 2. Phân tích | Bước 2 | 2 Phân tích | AI |
| 3. Chốt hướng | Bước 3, `3 confirm` | 3 Nghiệp vụ, 4 Chốt hướng | **Bạn quyết định** |
| 4. Code | `4 approve` | 5 Code | **Bạn duyệt**, AI làm |
| 5. Kiểm chứng | Bước 5 | 6 Test, đối chiếu | AI |
| 6. Test tay | Có test case, chưa có chặng | 7 Test tay | **Bạn** |
| 7. Bàn giao | Chưa có | 8 Commit, MR | **Bạn** |

Quy tắc khi chạy song song:

1. Mỗi issue chọn **một** quy trình lúc bắt đầu, hiện thành nhãn trên dòng.
2. Cả hai **ghi cùng một khuôn hồ sơ** (`01`–`05`), nên chỉ cần một bộ đọc và một bảng tổng quan. Không tạo kho Obsidian thứ hai.
3. Chặng chỉ đọc (1, 2, 3, 5) của nhiều issue chạy cùng lúc được. Chặng Code: **mỗi repo chỉ một issue tại một thời điểm**.
4. Docs-as-State chạy trước. Quy trình 8 bước thử ở giai đoạn 4 trên khoảng 10 issue nhỏ, so số liệu rồi giữ lại cái tốt hơn. Duy trì cả hai mãi thì tốn công gấp đôi khi sửa quy tắc.

## 3. Quyết định

**Bạn đã chốt:** theo dõi trước, chạy AI từ Toolkit sau; mặc định mở kiểu "Việc cần tôi trước"; làm mockup bấm được trước khi code.

**Tôi chọn mặc định, bạn sửa được khi duyệt:**

| Mục | Mặc định | Lý do |
|---|---|---|
| Nơi chạy | Chỉ bản Desktop (`[AiLocalOnly]`) | Dùng file, git và đăng nhập Claude của máy; đúng quy tắc sẵn có trong `AGENTS.md` của ToolboxWeb |
| Vị trí | Nhóm JIRA, mục Hằng ngày, `/ai-work.html`, phím `G` rồi `V` | Dùng hằng ngày, cạnh màn Yêu cầu |
| Nguồn sự thật | File trong `TASK`; Toolkit không giữ bản sao trạng thái | Bạn và AI vẫn sửa file như cũ, không bao giờ lệch hai nơi |
| AI được dùng | Claude Code trước; Codex sau | 396 phiên Claude ở `D:\Gitlab`, tháng này Codex có 7 |
| Ghi Jira, commit, push, merge, chạy SQL | Toolkit và AI đều **không** tự làm | Giữ nguyên ranh giới hiện tại |

## 4. Mockup cũ thiếu gì và cách sửa

| Mockup cũ | Vấn đề | Bản mới |
|---|---|---|
| 8 thanh bước lặp trên mọi dòng, mọi trạng thái nổi như nhau | Nhìn 14 dòng đã rối, thật có 67 | Dòng gọn: việc cần làm và số ngày chờ; chu trình đầy đủ chỉ ở chi tiết |
| Lọc theo "tình trạng AI" | Không trả lời được "tôi phải làm gì trước" | Nhóm theo việc cần bạn, xếp theo số ngày chờ và độ ưu tiên |
| Duyệt bằng một đoạn chữ và một ô nhập chung | Không thấy từng câu hỏi, file sẽ sửa, bằng chứng | Thẻ từng quyết định, bảng Scope Lock, diff, bảng AC ↔ test |
| "AI đã làm gì" là danh sách viết sẵn cho mỗi bước | Không phải việc thật | Dòng thời gian từ sự kiện thật của phiên |
| Tab Token với 62%, 38% | Số giả, không có nguồn chắc chắn | Bỏ; chỉ hiện hạn mức khi đọc được số thật |
| Bảng theo trạng thái Jira | Trùng Kanban của màn Quy trình | Bảng theo 7 chặng của AI |

## 5. Thiết kế màn hình

```text
┌ Cần bạn 6 │ AI đang chạy 2 │ Chờ test tay 9 │ Sẵn sàng 3 │ Lệch Jira 14 ┐  [Danh sách|Bảng]
├───────────────────────────┬───────────────────────────────────────────┤
│ CẦN BẠN                   │ ABC-101 · edu · Docs-as-State · In Dev     │
│ ● ABC-101  2 quyết định   │ ✓Yêu cầu ✓Phân tích ●Chốt hướng ○Code …   │
│   Mẫu Excel riêng · 3 ngày│ ┌ VIỆC CỦA BẠN: trả lời 2 quyết định ────┐│
│ ● ABC-207  duyệt để code  │ │ DEC-01  STT chạy lại từ 1 mỗi nhóm?    ││
│ AI ĐANG CHẠY              │ │ Đề xuất: chạy lại từ 1. ▸ Bằng chứng   ││
│ ◐ ABC-088  sửa E0802.cs   │ │ [Đồng ý] [Đồng ý + bổ sung] [Làm khác] ││
│ CHỜ TEST TAY              │ └────────────────────────────────────────┘│
│ ○ ABC-150  0/9 test       │ Quyết định│Phạm vi│Thay đổi│Kiểm chứng│AI │Hồ sơ│
└───────────────────────────┴───────────────────────────────────────────┘
```

**Nhóm trong danh sách** (mỗi issue nằm đúng một nhóm, xét từ trên xuống):

| Nhóm | Điều kiện |
|---|---|
| Đã đóng (ẩn) | Jira ở nhóm trạng thái xong |
| Cần bạn: AI đang hỏi | Phiên đang chờ câu trả lời hoặc xin quyền (từ giai đoạn 2) |
| Cần bạn: lỗi | AI dừng vì lỗi, hoặc lệnh kiểm tra cuối cùng `Failed` |
| AI đang chạy | Có phiên đang hoạt động gắn với issue |
| Lệch Jira | Hồ sơ chưa code nhưng Jira đã qua Ready To Test |
| Cần bạn: quyết định | Còn ô `Open`, `Proposed`, `Rejected` |
| Cần bạn: duyệt code | Bước 3 `Ready for approval`, mọi ô đã chốt |
| Chờ kiểm chứng, chờ test tay | Bước 4 xong; Bước 5 chưa chạy, hoặc còn test case `User` chưa có kết quả |
| Sẵn sàng | Các trường hợp còn lại, kèm lệnh bước tiếp |

**Chi tiết issue.** Trên cùng là chu trình 7 chặng, ngay dưới là **một** khối "Việc của bạn lúc này". Các tab:

1. **Quyết định:** mỗi `DEC`/`MAP` một thẻ gồm câu hỏi, đề xuất, bằng chứng (thu gọn). Bốn lựa chọn: *Đồng ý* · *Đồng ý và bổ sung* · *Làm khác* (bắt buộc ghi) · *Không áp dụng* (bắt buộc lý do). Chúng khớp đúng quy tắc `[x]`/`[ ]` của `03-planning.md`, nên không tạo được tổ hợp sai. Phím `Y`, `E`, `N`, `J`/`K`; có "Đồng ý các câu đã xem".
2. **Phạm vi:** bảng Implementation Preview và Scope Lock. Trước khi duyệt code, tự kiểm: mọi ô đã chốt, có hash, repo không bận issue khác, file có đang sửa dở không.
3. **Thay đổi:** diff từng file, gắn nhãn *trong phạm vi* / *ngoài phạm vi*; cảnh báo khi file cũng nằm trong Scope Lock của issue khác đang mở. Script SQL hiện riêng.
4. **Kiểm chứng:** bảng AC ↔ test case ↔ bằng chứng. Test của bạn bấm *Đạt* / *Không đạt* kèm ghi chú; lệnh AI đã chạy hiện mã thoát thật.
5. **AI:** dòng thời gian phiên (đọc gì, sửa file nào, chạy lệnh gì, mất bao lâu, lỗi gì).
6. **Hồ sơ:** xem các file Markdown và mở yêu cầu Jira.

**Kiểu xem Bảng:** 7 cột theo chặng, thấy chỗ tắc. Không kéo thả, vì chặng chỉ đổi khi AI chạy hoặc bạn duyệt.

## 6. Chọn thư mục và số phận các file cũ

**Nguyên tắc: Toolkit thích nghi theo khuôn hồ sơ của bạn, không bắt hồ sơ đổi theo Toolkit.** Không thay thế, không tạo lại, không ghi đè file cũ. `D:\Gitlab\TASK` không nằm trong git nên ghi đè nhầm là không lấy lại được.

**Lần đầu mở màn hình:**

1. Bạn chọn thư mục làm việc một lần (`D:\Gitlab`), dùng hộp chọn thư mục của màn Tệp & thư mục. Toolkit nhớ lại; đổi được trong thiết lập.
2. Toolkit **chỉ đọc** để kiểm tra, rồi hiện bảng *Có / Thiếu / Không đọc được*: `AGENTS.md`, 6 file `prompts`, mẫu `ISSUE-001`, thư mục `issues`, các repo con, số hồ sơ đọc được.
3. Theo kết quả:

| Thư mục | Toolkit làm gì |
|---|---|
| Đủ khuôn (trường hợp của bạn, đã kiểm ngày 28/12/2026: đủ cả) | Dùng ngay, không ghi gì |
| Thiếu một phần | Nêu file thiếu; phần liên quan tạm khóa, phần còn lại vẫn dùng |
| Trống hoặc khuôn khác | Báo chưa có quy trình. Từ GĐ 4 có nút "Tạo phần còn thiếu": cho xem trước, chỉ tạo file **chưa tồn tại** |

**File cũ trong `D:\Gitlab` bị sửa, theo từng giai đoạn:**

| GĐ | File cũ bị sửa | Phần bị sửa | Ai sửa |
|---|---|---|---|
| 0 | Không có | | |
| 1a | Không có | | |
| 1b | `TASK\issues\<PROJECT>\<KEY>\02-analysis-and-plan.md` | Hai ô `Confirm` và `User response / note` dưới mỗi `DEC`/`MAP` | Toolkit, khi bạn bấm |
| 1b | `TASK\issues\<PROJECT>\<KEY>\04-test-cases.md` | Hai ô `Status` và `Evidence` của test case có Executor là `User` | Toolkit, khi bạn bấm |
| 2 | Không có (hook nằm ở `C:\Users\KhaiNPT\.claude\settings.json`) | | |
| 3 | `01`–`05`, `08-db_script` của **issue đang chạy**, và source trong Scope Lock bạn đã duyệt | Như khi bạn gõ lệnh trong Claude Code hiện nay | AI, khi bạn bấm chạy |
| 4 | Không có; chỉ **thêm** thư mục mới `TASK\prompts-8-buoc\` | | Claude soạn, bạn xem trước |

Hồ sơ phẳng cũ `TASK\<KEY>` theo cùng quy tắc. Issue đã đóng trên Jira thì chỉ xem, không sửa.

**Không sửa ở bất kỳ giai đoạn nào:** `AGENTS.md`, `README.md`, `AI_PROMPT_FLOW_AND_OPTIMIZATION.md`, 6 file `TASK\prompts`, mẫu `TASK\ISSUE-001`, `ASC.EMS_RULE.md`, `GLOBAL-CODING-GUIDELINES.md`, `ASC.EMS_SYSTEM_COMPONENTS.md`, `TASK\CTDT`, `TASK\SqlServerSchema`, `TASK\tools`, `web\CLAUDE.md`, `web\.claude`, `.codex` của các repo. (`.codegraph` do CodeGraph tự cập nhật như hiện nay.)

**Bảo vệ:**

- 1b: trước mỗi lần ghi, giữ bản cũ trong thư mục dữ liệu của Toolkit (`%LOCALAPPDATA%\Toolkit\agent-backup`), có nút khôi phục.
- 3: trước mỗi lượt chạy, sao lưu hồ sơ của issue đó và ghi mã băm của `AGENTS.md`, `prompts`, `ISSUE-001` và các file quy tắc; chạy xong mà file nào đổi thì báo ngay.
- 4: quy trình 8 bước được gọi thẳng bằng file prompt riêng của nó, nên không cần sửa `AGENTS.md`.

## 6b. Dữ liệu và ánh xạ

- **Đọc:** `01`–`05` và `08-db_script` trong `TASK\issues\<PROJECT>\<KEY>`, cộng hồ sơ phẳng cũ `TASK\<KEY>`. Trạng thái bước lấy từ bảng `Workflow Status`, chấp nhận các cách viết đang có (`Done`, `Completed`, `Done - Ready for approval`…).
- **Không đọc được thì nói rõ** và cho mở file; không đoán trạng thái.
- **Ghi vào hồ sơ chỉ hai loại:** dòng xác nhận dưới `DEC`/`MAP`, và cột Status/Evidence của test case `User`. Mỗi lần sửa đúng dòng đó, giữ BOM và CRLF, từ chối nếu file đã đổi từ lúc bạn mở. Cột `Status` của quyết định và hash vẫn do AI cập nhật ở `Bước 3 confirm`.
- **Jira:** đọc qua dịch vụ Jira sẵn có, theo nút Đồng bộ và nhớ lại kết quả; không tự đọc định kỳ.
- **Git:** chỉ lệnh đọc (`status`, `diff`, `log --grep`), dùng `--no-optional-locks`.

## 7. Theo dõi AI trực tiếp (giai đoạn 2)

Phần này là kế hoạch ban đầu; bản đã làm khác vài điểm, xem "Giai đoạn 2: đang có gì" ở đầu tài liệu.

Claude Code gửi sự kiện tới Toolkit bằng hook HTTP chính thức; bạn vẫn làm việc trong Claude Code như cũ.

- Sự kiện: `SessionStart`, `UserPromptSubmit`, `PreToolUse` (chỉ `AskUserQuestion`), `PostToolUse`, `PostToolUseFailure`, `Notification`, `Stop`, `StopFailure`, `SessionEnd`.
- Gắn phiên với issue bằng lệnh đã gõ (`edu ABC-101 Bước 3 confirm`); nếu không có thì bằng thư mục issue mà AI ghi vào. Không gắn được thì vào mục "Phiên khác".
- Trang hỏi thay đổi vài giây một lần theo con trỏ, như màn Tệp & thư mục; không giữ kết nối mở.
- Toolkit đóng thì Claude Code vẫn chạy bình thường. Toolkit báo "chưa nhận tín hiệu" khi hook chưa cài hoặc cổng 5180 bị chiếm.
- Cài hook: Toolkit cho xem đoạn sẽ thêm vào `~/.claude/settings.json`, sao lưu, rồi chỉ ghi khi bạn bấm.

## 8. Chạy AI từ Toolkit (giai đoạn 3)

Phần này là kế hoạch ban đầu; bản đã làm khác vài điểm, xem "Giai đoạn 3: đang có gì" ở đầu tài liệu.

- Gọi chính `claude.exe` trên máy bằng `claude -p`, thư mục làm việc `D:\Gitlab`, gửi **đúng lệnh ngắn bạn đang gõ**, nên không phải sửa `AGENTS.md`.
- **Phải nâng `claude.exe` trước:** bản cài riêng là 2.1.218, trong khi tự nạp `AGENTS.md` cần từ 2.1.277. Toolkit từ chối chạy bản cũ hơn. Ứng dụng Claude bạn đang dùng (2.1.358) không bị ảnh hưởng.
- Bước 1 luôn hỏi "có câu hỏi bổ sung không", mà chế độ chạy ngầm không có hộp hỏi. Toolkit hỏi bạn trước, rồi trả lời ở lượt thứ hai của cùng phiên (`--resume`).
- Thứ tự mở nút: Bước 1–3 → `3 confirm` → Bước 5 → sau cùng mới tới `4 approve`.
- Bước 4: hook của lượt chạy chặn sửa file ngoài Scope Lock và chặn `git push/commit/reset`. AI cũng sửa được file qua shell, nên chạy xong Toolkit đối chiếu lại với ảnh chụp trước khi chạy và báo file ngoài phạm vi.
- Gói Pro: mặc định một lượt chạy một lúc, việc khác xếp hàng. Có Dừng từng việc và Dừng tất cả.
- Chỉ cho máy của bạn. Điều khoản Anthropic không cho sản phẩm bên thứ ba dùng gói thuê bao thay người dùng, nên phải xem lại trước khi phát cho đồng nghiệp.

## 9. Thành phần code

Theo luồng chuẩn của repo: controller mỏng, nghiệp vụ trong `Services`, chữ ở `vi-VN.json` và `en-US.json`.

| Phần | File mới trong `src/ToolboxWeb.Web` |
|---|---|
| Đọc hồ sơ và git (đã có) | `Infrastructure/Agents/AgentWorkspace.cs`, `DossierReader.cs`, `Dossier.cs`, `MarkdownOutline.cs`, `GitReader.cs` |
| Ghi hồ sơ (đã có) | `Infrastructure/Agents/DossierWriter.cs` (đổi ô, hàm thuần), `DossierStore.cs` (ghi tệp, bản lưu) |
| Danh sách, chi tiết, diff (đã có) | `Services/Agents/AgentWorkService.cs` |
| Phiên và sự kiện (đã có) | `Domain/AgentSession.cs`, migration `AddAgentSessions`, `Services/Agents/AgentSessionService.cs`, `AgentLive.cs`, `Infrastructure/Agents/AgentSignal.cs` (đọc sự kiện), `AgentHookSetup.cs` (nối, ngắt), `AgentHookGateMiddleware.cs` (cửa nhận) |
| Hai quy trình, so sánh (đã có) | `Infrastructure/Agents/AgentWorkflow.cs`, `AgentTemplates.cs` và thư mục `Templates`, `AgentComparison.cs`, `Services/Agents/AgentCompareService.cs`, migration `AddAgentRunWorkflow` |
| Chạy AI (đã có) | `Domain/AgentRun.cs`, migration `AddAgentRuns`, `Services/Agents/AgentRunService.cs`, `AgentRunWorker.cs` (hàng đợi), `Infrastructure/Agents/AgentRunGuard.cs` (chốt chặn), `WorkspacePicture.cs` (so trước và sau), `AgentRunProgram.cs`, `AgentRunBackup.cs`, `AgentRunGateMiddleware.cs` |
| Trang (đã có) | `Controllers/AgentWorkController.cs`, `Views/AgentWork/`, `Content/js/agent-work.js`, `agent-work-rules.js`, `Content/css/agent-work.css` (tiền tố `aw-`) |

**Dùng lại, không viết mới:** `TextFileCodec`, `FilePathGuard`, `FileWatchService` (đọc ghi file an toàn, biết file đổi) · `AiCliPrograms`, `CliProcess`, `AiRedactor` · `McpGateMiddleware` làm mẫu cho cửa nhận hook · `files-markdown.js` · jsdiff và cách vẽ của `text-compare.js` · `jira-issue-view.js` · `_Splitter`, `.tbx-steps`, `.tbx-segmented`, `.tbx-tabs`, `.tbx-row`.

**Sửa file có sẵn:** `AppNavigation.cs`, `ToolboxRouteSlugs.cs`, `ServiceCollectionExtensions.cs`, `Program.cs` (GĐ 2), `AccountService` (xóa dữ liệu phiên khi xóa tài khoản), hai file ngôn ngữ, và tài liệu **của repo ToolboxWeb** (`AGENTS.md`, `docs/AI_PLAN.md`, `docs/GLOSSARY.md`; không phải `D:\Gitlab\AGENTS.md`). Đường dẫn `D:\Gitlab` và `TASK` là thiết lập trong `AiRules`, không ghi cứng.

## 10. An toàn

Phần này là **vùng riêng**, tách khỏi các tính năng AI hiện có. `docs/AI_PLAN.md` đang quy định "AI không có công cụ, không ghi gì, không lưu nội dung"; quy định đó giữ nguyên cho `IAiTaskService`. Duyệt kế hoạch này nghĩa là bạn đồng ý hai ngoại lệ:

1. Claude Code do Toolkit khởi động được đọc và sửa source trong phạm vi bạn đã duyệt (GĐ 3).
2. Toolkit lưu 30 ngày sự kiện phiên: tên công cụ, đường dẫn, dòng lệnh đã che và cắt ngắn, thời gian, kết quả. **Không** lưu câu lệnh bạn gõ ngoài mã issue và bước, nội dung file, hay kết quả lệnh. Câu AI hỏi bạn chỉ giữ trong bộ nhớ để hiện lên màn hình. Phiên mở ngoài thư mục làm việc bị bỏ ngay.

Cửa nhận hook chỉ nhận từ máy này, cần mã riêng, từ chối mọi request có `Origin`. Chữ từ Jira, hồ sơ và AI luôn hiện dạng chữ hoặc qua DOMPurify.

## 11. Giai đoạn và điều kiện qua cổng

Xong mỗi giai đoạn thì dừng để bạn xem.

| GĐ | Làm | Qua khi |
|---|---|---|
| **0. Mockup** | Một file HTML bấm được trong `Desktop\AI` (giữ nguyên bản cũ), đúng token, font, khung Toolkit; khoảng 12 issue giả đủ mọi trạng thái; sáng/tối, 1440 và 390 px. Lưu kế hoạch này thành `docs/AI_WORK_PLAN.md` | Bạn duyệt bố cục, tên gọi và luồng trả lời quyết định |
| **1a. Tổng quan** | Chọn và kiểm tra thư mục; đọc hồ sơ, danh sách, bảng, chi tiết, diff; chỉ đọc | Đọc đúng ít nhất 98% trong 214 hồ sơ, phần còn lại được báo rõ; 10 issue bạn chọn khớp với thực tế |
| **1b. Duyệt** | Ghi quyết định và kết quả test tay vào hồ sơ; nút chép lệnh bước tiếp | 5 issue thật trả lời trong Toolkit, `Bước 3 confirm` nhận đúng cả 5 |
| **2. Trực tiếp** | Hook, dòng thời gian, báo khi AI hỏi, xong hoặc lỗi | Một tuần dùng thật: không phiên nào chậm đi thấy rõ, gắn đúng issue ít nhất 95% phiên dùng lệnh ngắn |
| **3. Chạy từ Toolkit** | Hàng đợi, chạy từng bước, dừng, chặn ngoài phạm vi | 10 issue: không file nào ngoài phạm vi lọt mà không báo |
| **4. Hai quy trình, đo** | Thêm cấu hình 8 bước (prompt mới ở thư mục riêng); "Tạo phần còn thiếu" cho thư mục mới; tự chạy 1→2→3 và 5; bảng so sánh | Khoảng 10 issue mỗi bên, chọn một quy trình để giữ |

Số liệu so sánh: thời gian chờ bạn, số lần làm lại, file ngoài phạm vi, tỷ lệ issue có Bước 5, tỷ lệ test tay đã chạy.

## 12. Kiểm chứng

- **Không đụng file cũ:** so mã băm toàn bộ `TASK` trước và sau khi chọn thư mục, mở mọi tab ở GĐ 1a: phải giống hệt.
- **C#:** `DossierReaderTests` với hồ sơ mẫu tự soạn (gọn, cũ, thiếu bảng, chữ đậm, ô lạ); `DossierWriterTests` chứng minh chỉ đúng một dòng đổi, BOM và CRLF còn nguyên, file đã đổi thì từ chối. Cửa hook: sai mã, có `Origin`, đang tắt.
- **JS:** `node --test tests/js/agent-work-rules.test.js`: mỗi issue đúng một nhóm, tổng các nhóm bằng tổng danh sách; thêm `css-rules.test.js`.
- **Dữ liệu thật:** chạy bộ đọc trên cả 214 hồ sơ, đối chiếu với số ở mục 1. Thử ghi **chỉ trên bản sao** của `TASK`.
- **Giao diện:** thêm trang vào `tests/ui/pages.spec.js`; 1440 và 390 px, sáng và tối, không lỗi console, không cuộn ngang.
- **GĐ 3:** mở rộng `tests/FakeCli` để giả luồng `stream-json`, rồi thử một issue thật do bạn chỉ định.

```powershell
dotnet run --project src\ToolboxWeb.Web\ToolboxWeb.Web.csproj -- --desktop --environment Development --Jira:UseFakeData=true --Desktop:DataRoot=$env:TEMP\toolkit-aiwork
```

## 13. Rủi ro và điều chưa kiểm

- Chưa thử hook HTTP trên máy này: độ trễ mỗi lần gọi công cụ, và Claude Code báo gì khi Toolkit đóng. Đây là việc đầu tiên của GĐ 2.
- Chưa chạy `claude -p` với quy trình của bạn. Luồng hai lượt ở mục 8 là suy ra từ `AGENTS.md` và tài liệu.
- AI đổi mẫu hồ sơ thì bộ đọc có thể hụt. Mục 1 (chọn thư mục) liệt kê từng hồ sơ chưa đọc hết kèm lý do, và bước nào ghi chữ gì (2026-12-29).
- Nhật ký không có bảng `Workflow Status` (gặp ở DNTUM-1182): `DossierStepLines` đọc từ các dòng "Step 3 – …", "Bước 2 R2 Completed". Lời ghi sau cùng của mỗi bước được tính; làm lại một bước thì các bước sau về "chưa làm"; bước chỉ được nhắc tên thì để "chưa rõ". Hồ sơ như vậy luôn có ghi chú và Toolkit không tự chạy bước kế cho nó. Bảng này chỉ có trong mẫu `ISSUE-001`, `AGENTS.md` và prompt không nhắc, nên có thể gặp lại.
- Việc chia cụm ("CUM-01 Done; CUM-02 Pending approval"): bước chỉ xong khi mọi cụm xong. "Previous implementation superseded" là phải làm lại.
- Diff trong checkout dùng chung không tách tuyệt đối theo issue khi hai issue sửa cùng một file; màn hình chỉ cảnh báo được.
- Bạn cần phát hành bản Desktop mới để dùng hằng ngày.
- Repo đang có 9 file sửa dở của việc khác (lập lịch, `JiraClient`): không đụng vào. Làm trên `khainpt_dev`, chỉ commit khi bạn bảo.

**Nên dọn ở quy trình hiện tại, không bắt buộc:** chạy Bước 5 sau mỗi lần duyệt code; nâng `claude.exe`; bỏ hook `SessionStart` trong `~/.claude/settings.json`, vì Claude Code đã tự nạp `AGENTS.md` còn hook chỉ đưa vào được đoạn xem trước khoảng 2 KB.

## 14. Làm lại theo issue Jira (kế hoạch duyệt ngày 30/12/2026)

Phần này thay các phần trước ở những chỗ khác nhau.

| GĐ | Trạng thái |
|---|---|
| 1. Danh sách theo Jira, thanh chạy trên issue | Xong ngày 30/12/2026 |
| 2. Quy trình 6 và 3 bước, vai trò, chạy cụm | Xong ngày 30/12/2026 |
| 3. Subtask và chốt xong lên Jira | Xong ngày 30/12/2026 |
| 4. Chạy song song và chia nhánh | Code xong ngày 30/12/2026, chờ chủ dự án thử |

Khác với kế hoạch ở GĐ 2:

- Trong quy trình 3 bước, Bước 2 chia thành `2a` (kiểm tra, đề xuất) và `2b approve` (xử lý), vì phải dừng cho chủ dự án duyệt ở giữa.
- Mỗi lượt chạy đúng một bước, cụm nối các lượt lại. Trước đây 1, 2, 3 chạy chung một phiên.
- Hộp Giao việc bỏ hẳn; thanh chạy trên issue thay nó.
- Mức dùng từng lượt chưa hiện trên màn hình, chỉ có ở bảng So sánh.

Kết quả kiểm GĐ 2 với Claude Code thật (2.1.358, model nhỏ, thư mục mẫu, không vào Jira):

- 6 bước, chạy tới Bước 5: AI hỏi đúng hai câu nghiệp vụ, trả lời được khi hỏi lại, sửa đúng hai tệp đã duyệt qua vai `dev`, vai `qa` tìm thêm được rủi ro về kiểu dữ liệu. Bước 6 chưa chạy riêng, nhưng là phần 3 bước dùng lại.
- 3 bước, chạy trọn: AI viết script chỉ đọc rồi dừng, đọc tệp kết quả, đề xuất đúng nguyên nhân, sửa lại theo góp ý, soạn bàn giao. Không có commit nào.
- Yêu cầu mơ hồ bị hỏi lại đúng ba ý M1, M2, M3.
- Mỗi lượt mất 20 giây đến gần 2 phút với model nhỏ. Model lớn và repo thật sẽ lâu và tốn hơn; chưa đo.
- Chưa kiểm: repo thật của công ty, issue nhiều repo, chụp ảnh ở Bước 5.

GĐ 3, ngoài kế hoạch:

- Subtask đã có mà thiếu ước lượng thì được điền giờ, vì prompt Bước 2 cho AI đề xuất cả loại này.
- Subtask quá 8 giờ có nút Chia nhỏ ngay trong hộp tạo.
- Ô chọn nhiều issue trong danh sách làm trước ở đây; GĐ 4 dùng lại để chạy nhiều issue.
- Chưa làm: tạo subtask không tự chuyển trạng thái issue cha.

GĐ 3 mới thử với Jira giả: tạo, chia nhỏ, điền giờ, mất kết nối giữa chừng, log giờ, chỉ đổi trạng thái, hủy. Chưa ghi gì lên Jira thật.

GĐ 4, khác với kế hoạch:

- Repo từ khoảng 40.000 tệp mặc định không tách bản riêng, không chỉ `portal_v2`: tạo bản riêng của `web` (60.800 tệp) mất 6,5 phút, của `edu` (18.600 tệp) mất 19 giây. Bật được từng repo ở "Cách chạy".
- Đưa code về bằng `merge-tree` rồi `read-tree`, không dùng bản vá. Bản vá chỉ để sao lưu.
- Tệp ngoài phạm vi không tự được đưa về; người dùng phải tick.

Kết quả kiểm GĐ 4:

- `edu` (bản sao của repo thật): build được project `PMT.EMS.EDU.TKB` trong bản riêng, sau khi build `PMT.EMS.Common` trước, vì project này lấy DLL từ `bin` của project kia. AI được dặn việc này.
- Claude Code thật (model nhỏ, thư mục mẫu): hai issue cùng một repo chạy song song Bước 4 và 5, mỗi issue sửa đúng một tệp trong bản riêng, repo chính không đổi; đưa cả hai về, commit, chương trình chạy đúng.
- Chưa kiểm: build trong bản riêng của `web`, repo frontend có `node_modules`, issue nhiều repo với Claude thật.

Kết quả kiểm GĐ 1 với Jira thật (chỉ đọc, chạy bằng chính `AgentIssueService`): 155 issue của chủ dự án, khớp với cách đếm độc lập; gồm cả issue còn mở mà subtask của chủ dự án đã xong trong 90 ngày. Một số issue có hàng trăm subtask, nên phần đọc subtask tự chia nhỏ khi Jira không trả hết trong một lần.

### Context

**Vì sao làm lại.** Màn hình hiện tại đếm theo thư mục hồ sơ trong `D:\Gitlab\TASK`, nên thiếu 69 trên 126 issue bạn đang mở và không thấy subtask. AI chỉ chạy một lượt một lúc. Muốn giao việc phải mở hộp thoại rồi nhập mã, repo, bước.

**Kết quả mong muốn.** Mở màn hình là thấy đúng việc Jira của bạn kèm subtask. Chọn repo, quy trình, prompt, số bước ngay trên issue rồi bấm Chạy. Nhiều issue chạy cùng lúc, mỗi issue một nhánh riêng. Chỗ nào cần bạn thì dừng và báo.

**Bạn đã chốt (30/12/2026):**
- Subtask: AI đề xuất, bạn bấm mới tạo lên Jira.
- Chốt xong có 2 dạng: (1) xong + log giờ, có thể kèm chuyển trạng thái; (2) chỉ đánh dấu xong, dù AI còn dở.
- Bàn giao: đưa code về nhánh đang làm ở dạng **chưa commit**, bạn tự commit, push, tạo MR.
- Giữ cả ba quy trình để chọn: Docs-as-State, 6 bước, 3 bước. Quy trình 8 bước chưa từng dùng, được thay bằng 6 bước.

**Đã kiểm trên máy:** `claude.exe` là 2.1.358, đủ mới (cần từ 2.1.295). `TASK\prompts-8-buoc` đã được chủ dự án tạo ngày 29/12/2026 (kế hoạch ban đầu ghi nhầm là chưa tạo); chưa issue nào dùng, GĐ 2 phải tính tới thư mục này. 7 repo đã xem đều chưa có bản làm việc phụ.

### Tôi đề xuất thêm hoặc làm khác

| Yêu cầu của bạn | Đề xuất | Vì sao |
|---|---|---|
| PM là agent chính | **Toolkit điều phối giữa các issue; PM điều phối trong một issue** | Xếp hàng, khóa repo, dừng, chạy tiếp cần chính xác và không nên tốn lượt AI |
| Khảo sát, Dev, QA | Thêm vai **Dữ liệu** (viết script SQL kiểm tra, script sửa, cách quay lại) | Quy trình 3 bước chủ yếu là việc này; tách ra thì Dev không phải lo SQL |
| Bàn giao theo skill | Mỗi vai một tệp hướng dẫn riêng, bàn giao bằng **phiếu cố định**: đã làm gì, bằng chứng, còn vướng, việc cho vai sau | Vai sau chỉ đọc phiếu và tệp cần thiết, đỡ tốn lượt dùng |
| QA kiểm tra | QA chạy với ngữ cảnh mới, không thấy lập luận của Dev, không được sửa code | Người viết tự kiểm thường bỏ sót |
| Số bước | Cụm dừng ở chỗ cần bạn rồi **nhớ phần còn lại**; bạn trả lời xong bấm **Chạy tiếp cụm** | Đúng ý "tiếp tục thì chạy tiếp cụm" |
| Chạy nhiều issue | Mặc định 2, chỉnh được 1–4 | Mỗi lượt có thêm các vai phụ; gói Pro có hạn mức chung |
| Không quá 8h/ngày | Kiểm cả **tổng giờ trong ngày**, tính việc đã có trong Lập lịch, rồi gợi ý ngày hạn | Hai subtask 5h cùng ngày vẫn là quá tải |

### Màn hình mới

```text
[Của tôi ▾ | JQL… | Bộ lọc đã lưu ▾] [Tìm] [Repo ▾]      Đang chạy 2/2 · chờ 1  [Đồng bộ] [Danh sách|Bảng|So sánh]
Cần bạn 4 │ AI đang chạy 2 │ Chờ kiểm 6 │ Sẵn sàng 9 │ Chưa bắt đầu 69 │ Đã xong
┌ danh sách ───────────────────┬ chi tiết ───────────────────────────────────────────────┐
│ ☑ ABC-101 Story · In Dev     │ ABC-101 · In Developing · hạn 05/01 · tôi được giao      │
│   Mẫu Excel riêng            │ Quy trình [6 bước ▾] Repo [web ×][edu ×][+] Prompt [▾]   │
│   3 subtask (2 của tôi) 1/3  │ Số bước [1 ▾]                      [▶ Chạy Bước 2]       │
│   ●●○○○○ Trả lời 2 câu       │ ✓1 Tiếp nhận ●2 Phân tích ○3 Chốt ○4 Code ○5 Đối chiếu ○6│
│ ☐ ABC-207 …                  │ ┌ Việc của bạn: trả lời 2 câu ────────────────────────┐  │
│ [Chạy 2 issue đã chọn]       │ Tab: Issue │ Subtask │ Quyết định │ Phạm vi │ Thay đổi │… │
└──────────────────────────────┴─────────────────────────────────────────────────────────┘
```

- **Danh sách:** issue giao cho bạn, hoặc có subtask giao cho bạn. Issue đã xử lý bằng AI vẫn hiện, kể cả khi đã chuyển cho người khác.
- **Tab Subtask:** tất cả subtask, gồm người làm, trạng thái, estimate, đã log, ngày hạn. Subtask của bạn được tô nổi.
- **Tab Issue:** nội dung, bình luận, tệp đính kèm, dùng chung màn chi tiết Jira có sẵn.
- **Thanh chạy ngay trên issue** thay cho hộp Giao việc. Lựa chọn được nhớ theo từng issue. "Prompt" là một prompt bổ sung lấy từ màn Không gian prompt, không bắt buộc.
- **JQL:** gõ tay, chọn bộ lọc yêu thích của Jira hoặc bộ đã lưu. Kết quả là subtask thì hiện issue cha. Có ô "chỉ việc của tôi", bật sẵn.
- **Sửa luôn 4 điểm lệch đã báo hôm trước:** Jira đã qua Ready To Test thì ra khỏi "Cần bạn"; việc vừa đổi trong 3 ngày lên đầu nhóm; issue không còn trên Jira được ghi rõ; chưa chạy bước kiểm chứng không còn giữ issue đã xong.

### Quy trình 6 bước

| Bước | Vai | AI làm | Dừng chờ bạn khi |
|---|---|---|---|
| 1 Tiếp nhận | PM | Toolkit tạo hồ sơ theo mẫu, PM đọc Jira, xét độ rõ | Yêu cầu mơ hồ; bạn trả lời hoặc bấm **Bỏ qua** |
| 2 Phân tích và nghiệp vụ | PM, Khảo sát | Tìm luồng xử lý trong code; đề xuất subtask và giờ; đặt câu hỏi kèm đề xuất | Có câu hỏi, hoặc có subtask chờ tạo. Có ô **Hỏi lại AI** ở từng câu |
| 3 Chốt nghiệp vụ | PM | Chốt hướng, phạm vi tệp, test; ghi nghiệp vụ đã chốt | Luôn dừng, chờ bạn duyệt |
| 4 Code | Dev, Dữ liệu | Sửa đúng tệp đã duyệt, build, tóm tắt | Build lỗi 3 lần, hoặc cần tệp ngoài phạm vi |
| 5 Đối chiếu | QA | So với tiêu chí, chạy test, chụp ảnh nếu được | Luôn dừng: bạn ghi đạt hoặc góp ý; có góp ý thì quay lại Bước 4 |
| 6 Bàn giao | PM | Nội dung commit, mô tả MR, cách chạy DB và quay lại | Bạn commit, push, tạo MR |

**Yêu cầu mơ hồ là gì** (chưa xét nghiệp vụ). Thiếu một trong ba ý đầu, hoặc gặp một trong ba ý sau, thì hỏi:
1. Không biết màn hình hay chức năng nào.
2. Không biết hiện tại ra sao, hoặc lỗi không có cách tái hiện.
3. Không biết kết quả mong muốn là gì.
4. Mô tả, bình luận và ảnh mâu thuẫn nhau.
5. Dựa vào tệp hay liên kết không mở được.
6. Gộp nhiều việc không liên quan.

Mỗi câu hỏi phải nói rõ thuộc ý nào. Bấm Bỏ qua thì AI ghi điều nó tự hiểu vào hồ sơ và đi tiếp.

**Chấm giờ:** mỗi subtask chấm 1–5 điểm theo độ phức tạp, so với các subtask tương tự đã xong của bạn, rồi ra giờ. Quá 8h thì phải chia. Toolkit kiểm lại, không tin số của AI.

### Quy trình 3 bước (kiểm tra và sửa lỗi)

| Bước | Diễn biến |
|---|---|
| 1 Tiếp nhận | Toolkit tạo hồ sơ; AI kiểm subtask và giờ, đề xuất nếu thiếu; ghi nội dung |
| 2 Kiểm tra và xử lý | AI viết script chỉ đọc → **bạn chạy, kéo thả tệp kết quả vào issue** → AI đọc và đề xuất → **bạn chốt hướng** → AI sửa → **bạn kiểm lại**; chưa đạt thì lặp |
| 3 Bàn giao | Như Bước 6 ở trên |

Không cần script thì AI đi thẳng tới phần đề xuất. AI không tự kết nối cơ sở dữ liệu. Script kiểm tra có lệnh ghi thì Toolkit cảnh báo trước khi bạn chạy.

### Chia nhánh và chạy song song

1. Tới bước Code, Toolkit tạo cho mỗi repo của issue một bản làm việc riêng ở `D:\Gitlab.wt\<MÃ>\<repo>`, nhánh `ai/<MÃ>`, tách từ nhánh bạn đang làm.
2. AI chỉ sửa trong đó, nên hai issue cùng repo không giẫm lên nhau. Các bước chưa code chỉ đọc repo chính.
3. Bàn giao, bạn bấm **Đưa về nhánh chính**: Toolkit thử trước, không xung đột thì đưa code về ở dạng đã stage, chưa commit. Xung đột, hoặc tệp đó đang sửa dở ở nhánh chính, thì không động vào gì và báo rõ tệp nào.
4. Bạn commit xong, Toolkit kiểm code đã nằm trong commit rồi mới xóa nhánh và thư mục tạm. Chưa thấy commit thì không xóa.

- AI vẫn chỉ được **xem** git. Chỉ Toolkit chạy lệnh tạo, đưa về, xóa, và chỉ khi bạn bấm chạy hoặc bàn giao.
- `packages` và `node_modules` không nằm trong git, nên được nối từ repo chính. Khi xóa phải gỡ chỗ nối trước, nếu không sẽ xóa nhầm thư mục thật.
- `portal_v2` có 450.000 tệp, tạo bản riêng rất nặng: mặc định không tách nhánh, mỗi lúc chỉ một issue được code trong repo này. Đổi được theo từng repo.

### Các giai đoạn (xong mỗi giai đoạn thì dừng để bạn thử)

Giai đoạn 1 xong là đã thay được cách xem hiện nay. Đường dẫn dưới đây tính từ `src/ToolboxWeb.Web`.

#### GĐ 1. Danh sách theo Jira và thanh chạy trên issue
- `Services/Agents/AgentIssueService.cs` (mới): ghép việc Jira với hồ sơ. Dùng lại cách đọc của `JiraRequestService.GetAsync` (việc của tôi và issue cha), thêm một lần đọc `parent in (…)` để lấy đủ subtask của mọi người.
- Bảng mới `AgentIssue` (người dùng, mã, quy trình, repo, prompt, đã chốt xong lúc nào) và migration chỉ thêm bảng; thêm vào `AccountService.DeleteAccountAsync`.
- `agent-work-rules.js`: nhóm "Chưa bắt đầu" và 4 điểm lệch. `agent-work.js`: tách danh sách, thanh chạy, tab Subtask ra tệp riêng vì tệp đang 1.592 dòng.
- Dùng lại `_JiraIssueView.cshtml` cùng `jira-issue-view.js`, `_JiraJqlBlock.cshtml`, `GetFavouriteFiltersAsync`.
- Chốt xong dạng 2 (chỉ đánh dấu), có nút mở lại.

#### GĐ 2. Quy trình 6 và 3 bước, vai trò, chạy cụm
- `AgentWorkflow.cs` và `WORKFLOWS` trong `agent-work-rules.js`: thay `eight` bằng `six`, thêm `three` có các chặng con của Bước 2. Bộ mẫu ở `Infrastructure/Agents/Templates`: `prompts-6-buoc` (gộp từ bộ 8 bước), `prompts-3-buoc`, `vai-tro`.
- Toolkit tạo tệp hồ sơ trước khi gọi AI, chỉ tạo tệp chưa có.
- Vai trò truyền cho Claude Code bằng `--agents <tệp>` trong `AgentRunProgram.Arguments`. Vai phụ không hỏi được bạn, nên trả câu hỏi về cho PM hỏi. Chạy vai phụ ở chế độ chờ, không cho gọi thêm vai con.
- `AgentRunGuard`: biết lời gọi của vai nào qua `agent_type`; chỉ Dev được ghi source, chỉ sau khi duyệt.
- `AgentRun` thêm mã cụm và số bước còn lại; `AgentRunWorker.FollowAsync` chạy tiếp theo cụm. Xong cụm thì số bước về 1. Lỗi, câu hỏi, tệp ngoài phạm vi đều dừng cụm và báo cạnh đồng hồ.
- Hỏi lại AI theo từng câu; kéo thả tệp kết quả và ảnh vào `attachments` của hồ sơ; bảng So sánh hiện cả ba quy trình.

#### GĐ 3. Subtask và chốt xong lên Jira
- Bảng subtask đề xuất đọc từ hồ sơ, sửa được, tạo bằng `ToolboxJiraSubtask.write` (đã có chống tạo trùng). Gợi ý ngày bằng `jira-schedule-rules.js`.
- Chốt xong dạng 1: mở `jira-worklog.js`, tùy chọn thêm `jira-move.js`. Ghi Jira thành công thì mới đánh dấu xong. Chọn được nhiều issue.

#### GĐ 4. Chạy song song và chia nhánh
- `AgentRunWorker`: từ một lượt thành nhiều lượt, mỗi lượt một mã riêng; khóa theo issue, và theo repo khi không tách nhánh. Hết hạn mức thì dừng cả hàng đợi như hiện nay.
- `Infrastructure/Agents/GitWorktrees.cs` (mới): tạo, đưa về, xóa. `GitReader` giữ nguyên là chỉ đọc.
- `WorkspacePictures`: so sánh theo bản làm việc của issue. Thay đổi ở chỗ dùng chung khi nhiều lượt đang chạy thì ghi "không chắc của lượt nào".
- Chọn nhiều issue rồi chạy một lần.

Làm chia nhánh cuối cùng vì đây là phần duy nhất Toolkit ghi vào git, nên cần quy trình ổn định trước.

### Không đổi

- Không sửa `AGENTS.md`, 6 prompt cũ, `ISSUE-001` và 215 hồ sơ. Prompt mới nằm ở thư mục riêng, bạn xem trước rồi mới bấm tạo.
- AI không commit, push, chạy SQL hay ghi Jira. Mọi lần Toolkit ghi Jira đều có hộp xác nhận.
- Chỉ có ở bản Desktop.

### Rủi ro cần biết

- **Hạn mức gói Pro:** nhiều vai và nhiều issue dùng hết nhanh hơn. Màn hình hiện mức dùng từng lượt; GĐ 2 sẽ đo thật rồi chỉnh vai nào dùng model nhẹ hơn.
- **Chụp ảnh ở Bước 5:** chỉ tự chụp được trang web mở được bằng địa chỉ và không cần đăng nhập. Form của `edu` và trang cần đăng nhập thì bạn dán ảnh vào.
- **Build trong bản làm việc riêng** của `edu` và `web` chưa thử. Việc đầu tiên của GĐ 4 là thử trên bản sao; repo nào không build được thì chuyển sang không tách nhánh.
- Tạo subtask, log giờ và chuyển trạng thái từ màn này cần bạn chỉ định một issue thử trên Jira thật.

### Kiểm tra

- C#: `dotnet test … --filter "FullyQualifiedName~Dossier|FullyQualifiedName~Agent"` rồi toàn bộ; `tests/FakeCli` giả nhiều lượt cùng lúc, dừng giữa cụm, chạy tiếp, hết hạn mức, vai không được phép ghi.
- `GitWorktrees` thử trên repo tạm: có tệp dở, xung đột, chưa commit thì không xóa, gỡ chỗ nối không mất `packages`.
- JS: `node --test` cho `agent-work-rules`, `localization`, `css-rules`, `knowledge`; mỗi issue đúng một nhóm.
- 215 hồ sơ thật: đọc trước và sau phải giống nhau. Chỉ đọc; mọi lần thử ghi làm trên bản sao.
- Claude Code thật trên thư mục mẫu: trọn 6 bước và 3 bước, có yêu cầu mơ hồ, có câu hỏi lại.
- Giao diện: `tests/ui`, 1440 và 390 px, sáng và tối, không lỗi console.
- Đối chiếu danh sách với Jira thật (chỉ đọc): đủ issue giao cho bạn và issue có subtask của bạn.

### Tài liệu và cách làm

- Cập nhật cùng lúc: `docs/AI_WORK_PLAN.md`, `docs/knowledge/ai-work.md` (các quy tắc đổi: chạy một lượt một lúc, git chỉ đọc, hai quy trình), `docs/GLOSSARY.md`, hai tệp ngôn ngữ.
- Làm trên `khainpt_dev`. Repo đang có 7 tệp sửa dở, trong đó có `agent-work.js` và hai tệp ngôn ngữ: tôi giữ nguyên phần đó. Chỉ commit khi bạn bảo.
