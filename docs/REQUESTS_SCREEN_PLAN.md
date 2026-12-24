# Màn hình Yêu cầu (subtask Jira): kế hoạch triển khai

Lập ngày 22/12/2026. **Cả 5 giai đoạn A–E đã làm xong ngày 22/12/2026.** Chủ dự án tự thử các lệnh ghi (tạo subtask, log giờ, xóa log) trên Jira thật; các bước ở mục 9. Mục 2 ghi câu nào đã chốt, câu nào còn chờ.

Nguồn: mô tả của chủ dự án, mockup `YeuCau.html` (bản 22/12/2026 12:02), code trên nhánh `khainpt_dev`, và dữ liệu Jira thật đọc bằng `GET` ngày 22/12/2026 (chỉ ghi số liệu tổng hợp, không ghi mã issue). Chưa ghi gì lên Jira.

## 1. Kết luận chính

Thiết kế khả thi. Phần lớn nền đã có ở màn Quy trình: đọc issue, chuyển trạng thái nhiều bước, hộp xác nhận, nhật ký. Phần phải viết mới là phân loại 8 tab, tạo subtask và log.

Mockup có 6 điểm **không khớp Jira thật**, phải sửa thiết kế trước khi code:

| # | Mockup | Jira thật | Cách xử lý |
|---|---|---|---|
| 1 | Chuyển trạng thái xong mới log | 60/60 lượt log ở các subtask xong gần đây được ghi **trước** khi sang `Done`; không subtask nào `Done` mà chưa log. Có thể bước `Done` bắt buộc đã log (chưa xác minh) | Gộp một luồng, ghi theo thứ tự: các bước trước `Done` → log → `Done` (mục 6) |
| 2 | `To Do` → `Done` đi thẳng; `Done` → `In Progress` | `To Do` chỉ sang được `In Progress` hoặc `Rejected`. Muốn `Done` phải qua `In Progress` | Dùng bước chuyển Jira trả về và danh mục Workflow, không ghi cứng |
| 3 | `Done` luôn mở lại được | Thử 47 subtask `Done`: 45 không có bước nào, 2 có `Reopen` | Hướng chính là "Tạo subtask xử lý lại"; chỉ hiện `Reopen` khi Jira cho |
| 4 | Đẩy cha sang `Ready To Test` bằng một cú bấm | Story ở `In Developing` phải qua `Review Code`, tức là 2 bước và **bỏ qua việc review** | Hiện đủ các bước, cảnh báo riêng khi đi qua `Review Code` |
| 5 | Mọi cha đều có `Ready To Test` | Epic, Task, Build Release không có. Áp quy tắc của mockup cho 30 ngày gần nhất: 17 dòng "Chưa hoàn tất", trong đó 9 dòng là báo nhầm | Chỉ cảnh báo khi workflow của cha có mốc này (mục 4) |
| 6 | Cha luôn là của mình | Trong 185 issue cha của các subtask gần đây, 51 cha giao cho người khác hoặc chưa giao | Nói rõ cha của ai; đẩy cha của người khác phải xác nhận riêng |

Quy mô dữ liệu: hơn 2.000 subtask, nhưng chỉ 20 việc đang mở, 89 issue cha đang mở, 17 issue cha chưa có subtask. Vì vậy phải giới hạn thời gian cho việc đã xong; mặc định 30 ngày cho 108 dòng.

## 2. Quyết định của chủ dự án

Đã chốt ngày 22/12/2026: Q1, Q5, và subtask `Done` có cha không có mốc `Ready To Test` là "Đã hoàn tất". Q4 làm theo đề xuất trong giai đoạn A. Q6 chốt cho giai đoạn B: 1 subtask và 1 Story cha do chủ dự án chỉ định. Còn chờ: Q2, Q3 (trước giai đoạn D) và issue test cho giai đoạn C, D.

| # | Câu hỏi | Đề xuất hoặc quyết định | Lý do |
|---|---|---|---|
| Q1 | Thay màn Quản lý công việc hay thêm màn mới? | **Đã chốt: thêm màn mới "Yêu cầu"**, `/requests.html`, phím `G Y` | Màn hiện tại còn tìm kiếm JQL, bảng việc và xếp lịch tự động, mockup không có các phần này |
| Q2 | OT ghi vào đâu? | **Ghi vào ô "Over Time?" của WorklogPRO** qua API của nó; `[OT]` trong nội dung chỉ là dự phòng | Đã tìm thấy API (mục 6.4). Lệnh ghi còn phải thử một lần trên issue test |
| Q3 | Chuyển trạng thái + log: hai popup nối nhau hay một luồng? | **Một hộp thoại có các bước**, chỉ ghi lên Jira ở bước cuối | Hai popup nối nhau dễ để lại trạng thái dở dang: đã `Done` mà chưa log |
| Q4 | Khoảng thời gian của việc đã xong | 30 ngày, đổi được 60 hoặc 90 | Nhanh, vẫn đủ để đối chiếu |
| Q5 | Issue cha đã có subtask nhưng không cái nào của bạn có vào "Chờ tiếp nhận" không? | **Đã chốt: có.** Dòng ghi "(bạn chưa có subtask)". Subtask của người khác không được liệt kê ở đâu, chỉ đếm | Hiện là 19 issue: 17 chưa có subtask nào, 2 chỉ có subtask của người khác |
| Q6 | Issue test để thử lệnh ghi | Bạn chỉ định 1 Story và 1 subtask | `docs/JIRA_API.md` mục 5 bắt buộc |

Các mặc định còn lại (tên nhãn, phím tắt, khung giờ làm) nằm trong từng mục, sửa sau vẫn được.

## 3. Phạm vi và vị trí

- Nhóm JIRA, ngay sau "Quản lý công việc"; tên hiển thị "Yêu cầu" / "Requests", icon `inbox`, một mục trong `AppNavigation`.
- Chạy ở cả ba chế độ Server, Desktop, Web. **Không thêm bảng, không migration**: dữ liệu nằm ở Jira, lựa chọn hiển thị và bản nháp log nằm ở `localStorage` theo người dùng.
- Khung ứng dụng (thanh bên, tiêu đề, `Ctrl+K`, đồng hồ, avatar) đã có trong `_Layout`, không dựng lại như mockup.
- Không dùng Tailwind CDN, Google Fonts hay Material Symbols của mockup; chuyển sang `tokens.css`, `components.css`, Inter và Lucide.
- Không tự tải lại theo giờ (quyết định 11/12/2026): chỉ đọc khi mở màn, bấm Làm mới, hoặc sau khi ghi.

## 4. Quy tắc phân loại 8 tab

### 4.1 Mốc "Ready To Test trở về sau"

Không so theo thứ tự danh sách, vì workflow có vòng lặp (`In Testing` → `Review Code`). Quy tắc: đi từ **mọi trạng thái nhóm "chưa làm"**, không đi xuyên qua `Ready To Test` và các trạng thái nhóm xong; **trạng thái nào không tới được thì nằm sau mốc**, cùng với chính `Ready To Test`. Không lấy trạng thái đứng đầu danh sách làm điểm bắt đầu: trên Jira thật nó không phải trạng thái đầu của workflow.

- Workflow lấy từ `ToolboxJiraCatalog.workflowFor` trong trình duyệt, có cả nguồn `inferred` cho dự án không quản trị. Máy chủ không phân loại được ở bản Web, vì danh mục Workflow chỉ nằm trong trình duyệt.
- Chưa đồng bộ danh mục: dùng danh sách tên của mockup (`Ready To Test`, `In Testing`, `Ready to Release`, `Ready To Verify`, `In Verifying`, `Done`, `Closed`), không phân biệt hoa thường, và hiện ghi chú "Đồng bộ danh mục để phân loại chính xác".
- Workflow không có mốc này: subtask `Done` được tính là "Đã hoàn tất", không cảnh báo.

### 4.2 Bảng quy tắc

Trạng thái so theo **nhóm trạng thái** của Jira, không so theo tên, nên workflow khác vẫn chạy đúng.

| Tab | Điều kiện |
|---|---|
| Tất cả | Mọi dòng bên dưới, cộng subtask `Rejected` / `Cancelled` (có chip lọc riêng) |
| Chờ tiếp nhận | Issue cha đang mở, giao cho tôi, **tôi** chưa có subtask nào, chưa qua mốc |
| Đã tiếp nhận | Subtask thuộc nhóm "chưa làm" |
| Đang xử lý | Subtask thuộc nhóm "đang làm" |
| Đã hoàn tất | Subtask `Done`, và cha đã qua mốc, đã đóng, hoặc workflow của cha không có mốc |
| Chưa hoàn tất | Subtask `Done`, workflow của cha có mốc, cha chưa từng qua mốc hoặc lần trả về đã được xử lý lại |
| Đã mở lại | Subtask `Done` **trước** lúc cha bị kéo ngược qua mốc, và chưa có subtask nào của tôi tạo sau lúc đó |
| Ngày hôm nay | Việc chưa xong có hạn ≤ hôm nay. Tab này **giao với** các tab khác |

Sáu tab từ "Chờ tiếp nhận" đến "Đã mở lại" loại trừ nhau: `Tất cả = tổng 6 tab + số bị từ chối`. Đây là điều kiện kiểm thử tự động.

Điểm mockup xử lý sai hoặc bỏ sót:

- `Rejected` quá hạn đang lọt vào "Ngày hôm nay".
- Tạo subtask xử lý lại chỉ tắt cờ trong bộ nhớ, tải lại trang là cảnh báo đỏ quay lại. Quy tắc "chưa có subtask tạo sau lúc mở lại" giải quyết việc này.
- 14/17 issue chờ tiếp nhận **không có hạn**: xếp cuối danh sách, ghi "Chưa có hạn", và thêm chip lọc.
- Trạng thái chờ (`JiraRules.IsWaiting`) không bao giờ bị tính quá hạn, như các màn Jira khác.

Lưu ý: hiện không có issue cha nào của bạn đang bị mở lại, nên tab này phải kiểm bằng dữ liệu giả.

### 4.3 Đọc dữ liệu

`GET /JiraRequests/Data?days=30`; máy chủ dựng JQL và ghép dữ liệu, trang phân loại bằng `jira-request-rules.js`.

1. Subtask của tôi: đang mở, hoặc cập nhật trong N ngày.
2. Issue cha đang mở giao cho tôi, kèm `subtasks` (dùng luôn cho dòng tạm và tiến độ anh em).
3. Issue cha còn thiếu của bước 1 (`key in (...)`) để biết người thực hiện, hạn và dự án.
4. Cha đang mở có subtask nhưng không thấy của tôi ở bước 1: `parent in (...) AND assignee = currentUser()`, vì subtask của tôi có thể cũ hơn N ngày.
5. Lịch sử (`POST /JiraRequests/History`, `expand=changelog`), **chỉ** cho cha có subtask `Done`, chưa qua mốc, có mốc; rồi cho các subtask của cha đã từng bị kéo về.

Đo thật: 500 subtask mất 1,1 giây; lịch sử của cả 89 issue cha mất 3,4 giây và 871 KB, nên phải lọc như bước 5 (thực tế chỉ còn 7 issue ở mức 30 ngày, 11 ở mức 90 ngày). Danh sách hiện sau bước 4, nhãn "Đã mở lại" điền sau. Bước 5 lỗi thì danh sách vẫn dùng được, kèm thông báo và nút thử lại.

## 5. Giao diện

### 5.1 Bố cục

| Vùng | Thiết kế |
|---|---|
| Thanh công cụ | Ô lọc (`/` hoặc `Ctrl+P`), bộ đếm "12 / 108 việc", khoảng thời gian, sắp xếp (hạn, ưu tiên, cập nhật), giờ đọc gần nhất, Làm mới |
| Tiến độ log hôm nay | "Hôm nay đã log 5,5 / 8h", bấm để mở log các việc đang chọn |
| 8 tab | Chia đều trên một hàng từ 1200px; hẹp hơn thì cuộn ngang. Số đếm luôn là tổng của tab, không đổi theo ô lọc |
| Chip phụ | Quá hạn, Chưa có hạn, Chưa ước tính, Bị từ chối, Dự án |
| Danh sách | Các thành phần mỗi dòng như mô tả; nhãn cảnh báo luôn có chữ, không chỉ dựa vào màu |
| Chi tiết | Breadcrumb, mở trên Jira, chép mã, banner, chuyển trạng thái, nút **Log**, 3 tab |

Trên điện thoại (390px), mockup hiện bị vỡ: thanh bên chiếm nửa màn hình và 8 tab chồng chữ. Bản thật dùng danh sách toàn màn hình, chi tiết là lớp trượt, và nút "…" thay cho chuột phải.

### 5.2 Thuật ngữ

Theo `docs/GLOSSARY.md`, không trộn hai thứ tiếng trong một nhãn: "Subtask giả" → "Chưa có subtask"; Time Spent → "Thời gian làm"; Date Started → "Bắt đầu lúc"; Remaining Estimate → "Ước tính còn lại"; Work Description → "Nội dung"; Estimate → "Ước tính"; Due date → "Hạn". Giữ nguyên subtask, issue, log, OT và tên trạng thái của Jira.

### 5.3 Chọn nhiều

- Checkbox "Chọn tất cả" chỉ chọn dòng **đang hiện**. Đổi tab hoặc gõ lọc mà còn dòng đã chọn bị ẩn thì ghi rõ "Đã chọn 5 (2 không hiện)". Mockup không báo, dễ ghi nhầm việc.
- `Shift` + bấm để chọn một dải. Tối đa 50 việc mỗi lần, bằng giới hạn `JiraTransitionService.MaxIssues`.
- Nút Xử lý giữ 3 tùy chọn như mockup; tùy chọn không áp dụng được thì mờ và nói lý do.

### 5.4 Phím tắt (`Toolbox.keys`)

`J` / `K` việc kế và trước · `X` chọn · `T` chuyển trạng thái · `L` log · `N` tiếp nhận hoặc tạo subtask · `Shift+F10` menu dòng · `Esc` đóng lớp trên cùng.

### 5.5 Khung chi tiết

**Đổi ngày 25/12/2026 (chủ dự án yêu cầu):** các tab là Subtask, Issue cha, Lịch sử, Workflow (luôn ở cuối); issue chưa có subtask thì chỉ có Issue, Lịch sử, Workflow. "Subtask cùng cha" là một phần của tab Issue cha. Tệp đính kèm và bình luận nằm dưới mô tả của từng issue, bình luận ở dưới cùng. Phần này dùng chung cho các màn Jira (`Content/js/jira-issue-view.js`). Các dòng dưới đây là thiết kế ban đầu.

- **Nội dung:** mô tả subtask và issue cha (HTML của Jira, luôn làm sạch bằng DOMPurify), bình luận gần nhất.
- **Subtask cùng cha:** subtask của tôi, tiến độ, trạng thái, nút thêm (giai đoạn C). Subtask của người khác chỉ có một dòng đếm (Q5).
- **Lịch sử:** gộp chuyển trạng thái và log theo thời gian, lọc được từng loại, có tổng giờ.
- **Banner vàng** nêu "3/5 subtask đã xong". Nút đẩy cha chỉ là nút chính khi **mọi** subtask cùng cha đã xong; nếu chưa thì là nút phụ kèm cảnh báo.
- **Banner đỏ** nêu ai kéo về, lúc nào, từ trạng thái nào sang trạng thái nào, và bình luận gần thời điểm đó. Jira không có trường "lý do mở lại" như mockup.

## 6. Chuyển trạng thái và log

### 6.1 Một hộp thoại, ba bước

> **Đã làm (22/12/2026), gọn hơn thiết kế dưới đây:** một hộp duy nhất, không chia bước. Bảng log và ô "Sau khi log" (trạng thái đích) nằm cùng chỗ; nút "Ghi log và chuyển sang Done" là lời xác nhận. Thứ tự ghi luôn là **log trước, rồi mới đi hết các bước trạng thái**: log lỗi thì subtask giữ nguyên trạng thái cũ, không dở dang ở giữa đường. Chọn `Done` ở bất kỳ đâu thì hộp này mở ra; "Chỉ chuyển trạng thái, không log" đưa về hộp xác nhận cũ. `Rejected` và các trạng thái khác đi thẳng hộp cũ.

1. **Trạng thái.** Chọn trạng thái đích. Mỗi dòng có đường đi riêng, ví dụ `To Do → In Progress → Done`. Cảnh báo gồm: nhiều bước, lùi trạng thái, từ chối, giữ nguyên, bỏ qua vì chưa có subtask, Jira không cho lúc này.
2. **Log.** Bảng mỗi subtask một dòng (6.2).
3. **Xác nhận và ghi.** Tóm tắt từng việc, sau đó hiện tiến độ và kết quả từng dòng.

"Chỉ chuyển trạng thái" bỏ bước 2; "Chỉ log" bỏ bước 1. Trước bước 3 không có gì được ghi.

Thứ tự ghi cho **mỗi** subtask:

| Đích | Thứ tự |
|---|---|
| `Done` | các bước trước `Done` → log → `Done` |
| `In Progress`, `To Do` | chuyển → log (nếu có nhập) |
| `Rejected` | log (nếu có nhập) → chuyển |

Một bước lỗi thì dừng đúng subtask đó, không chuyển `Done` khi log chưa thành công; các subtask khác vẫn tiếp tục. Kết quả ghi rõ, ví dụ "Đã log 2h, chưa chuyển được sang Done: …", kèm nút chạy tiếp phần còn lại.

### 6.2 Bảng log

Các cột và cách sửa nội dung (rút gọn, nút sửa, khung rộng, OK, Esc) giữ như mô tả. Thay đổi so với mockup:

| Mockup | Bản thật |
|---|---|
| Mặc định `1h` cho mọi dòng | Để trống, kèm gợi ý bấm để nhận: ước tính còn lại, hoặc phần giờ còn thiếu trong ngày. Giờ sai là dữ liệu sai trên Jira |
| Nội dung lấy sẵn từ mô tả subtask | Để trống; gợi ý lần log trước hoặc tiêu đề. Mô tả là việc phải làm, không phải việc đã làm |
| Mọi dòng bắt đầu 10:30 | Nối tiếp nhau: dòng sau bắt đầu khi dòng trước xong, bỏ qua giờ nghỉ (mặc định 08:00–12:00, 13:30–17:30) |
| Bấm ra ngoài hoặc Esc là mất hết | Bấm ra ngoài không đóng; Esc thì giữ bản nháp tới khi tải lại trang |
| Tab All, Recent, Assigned không hoạt động | Bỏ. Thay bằng nút "Thêm subtask khác" |
| `Đã log` bị ghi đè | Đọc lại từ Jira sau khi ghi |

Thời gian nhận `1h 30m`, `1.5h`, `1,5h`, `90m`, `1d` (giờ mỗi ngày lấy từ `JiraRules.HoursPerDay`) và hiện lại số giờ đã hiểu.

### 6.3 Cải tiến

- **Đủ 8 giờ.** Trong 30 ngày qua, cả 20 ngày có log đều đúng 8 giờ. Hộp thoại hiện tổng theo ngày và nút **"Chia phần còn thiếu"** theo tỉ lệ ước tính, làm tròn 15 phút. Người dùng luôn xem và sửa trước khi ghi.
- **Gợi ý theo workflow.** Từ lúc subtask vào `In Progress` đến hiện tại, chỉ tính giờ làm và trừ giờ đã log. Đây là gợi ý, không tự điền.
- **Cảnh báo, không chặn:** quá 8 giờ mà không đánh dấu OT, trùng khung giờ, ngày nghỉ, vượt ước tính. **Chặn:** thời gian bằng 0, thời điểm ở tương lai, ngày lùi quá giới hạn của WorklogPRO (chủ dự án xác nhận ngày 22/12/2026 đây là ràng buộc của hệ thống).
- **Nhắc bước tiếp theo.** Log xong mà ước tính còn lại bằng 0: hỏi có chuyển `Done` không. Mọi subtask cùng cha đã xong: gợi ý đẩy cha.
- **Áp dụng cho mọi dòng:** ngày, OT, cách tính ước tính còn lại.

### 6.4 OT và WorklogPRO

**WorklogPRO trên Jira này có API đọc được bằng token đang dùng** (kiểm ngày 22/12/2026, chỉ `GET`): `/rest/com.deniz.jira.worklog/1.0/...`.

- Có đúng một thuộc tính: id `1`, "Over Time?", kiểu có/không, bắt buộc, mặc định `no`.
- 150 log của chủ dự án trong một năm: 147 log ghi `no`, 3 log không có thuộc tính. Đọc thêm 1.200 issue có log trong 120 ngày: 1.176 log ghi `no`, 741 log không có thuộc tính. **Không log nào có OT**, nên giá trị khi có OT (`yes`) là suy từ mặc định `no`.
- Có lệnh tạo log kèm thuộc tính (`POST /worklog`), **chưa chạy thử**. Log do API chuẩn của Jira tạo có thể thiếu ô "Over Time?".
- WorklogPRO đang đặt giới hạn: log lùi tối đa 1 ngày, trước tối đa 3 ngày. Hai vai trò được miễn (`/periods/exempt`); tài khoản của chủ dự án không có vai trò nào trong hai vai trò đó ở 8 issue đã đọc. Trong 334 log của chủ dự án (120 ngày) vẫn có 5 log ghi trễ hơn 1 ngày: 3 log trễ 2 ngày, trong đó có log tạo ngay sau nửa đêm, và 2 log trễ 4 ngày; chưa rõ vì sao Jira nhận.

Cách đã làm ở giai đoạn D: ghi mọi log, có OT hay không, qua WorklogPRO; đọc lại log vừa ghi để chắc là có và đúng ô OT. Máy chủ Jira không có WorklogPRO thì ghi bằng API chuẩn và ẩn ô OT. WorklogPRO có mà đang lỗi thì không ghi, vì ghi bằng API chuẩn sẽ mất ô OT.

Còn phải xác nhận khi chủ dự án thử: giá trị khi có OT, dạng `workStart`, câu trả lời khi thành công và khi bị từ chối.

### 6.5 Chống ghi trùng

`POST` log và tạo subtask không tự chống trùng: mất mạng giữa chừng rồi bấm lại là có hai bản ghi.

- Khóa nút khi đang ghi; máy chủ ghi tuần tự, không tự thử lại.
- Hết thời gian chờ thì trạng thái là "Chưa rõ", không phải "Lỗi". App đọc lại log của subtask, so người ghi, giờ bắt đầu, thời lượng và lúc tạo, rồi mới cho ghi lại.
- Trước khi tạo subtask, đọc lại cha: nếu vừa có subtask mới thì báo và hỏi lại.

## 7. Tiếp nhận và tạo subtask

Jira chỉ bắt buộc dự án, issue cha, loại issue và tiêu đề (đã kiểm ở 14 dự án và `TJ`, cùng loại `Sub-task`; tài khoản có đủ quyền tạo, sửa, chuyển và log).

| Trường | Mặc định |
|---|---|
| Tiêu đề | Tiêu đề cha; xử lý lại thì thêm `[Xử lý lại]` |
| **Sub-task Type** (mockup thiếu) | `Developing`; xử lý lại thì `Fixing bug`. Màn Thống kê dùng trường này để chia giờ |
| Trạng thái ban đầu | `To Do` (chủ dự án chốt lại 22/12/2026: tiếp nhận trước, đến ngày mới làm). Chọn `In Progress` thì tạo xong mới chuyển, vì Jira luôn tạo ở `To Do` |
| Ước tính | Để trống, có gợi ý `2h` `4h` `1d` |
| Hạn | Hạn của cha; cảnh báo nếu muộn hơn cha |
| Người thực hiện, ưu tiên | Tôi; theo cha |
| Mô tả | Để trống, có nút "Chép từ issue cha" |

- Bỏ "Mã mới: …-ST1": Jira tự cấp mã, không biết trước được.
- Tạo được mà chuyển `In Progress` lỗi: giữ subtask, báo rõ, cho thử lại riêng bước chuyển.
- **Tách nhiều subtask:** mỗi dòng một tiêu đề, tối đa 10, dùng chung các trường còn lại. Tạo lần lượt, dừng ở cái đầu tiên không được; phần đã tạo giữ nguyên, phần còn lại sửa rồi tạo tiếp.
- **Tùy chọn chuyển cha** sang `In Developing` (hoặc `In Progress`), mặc định bật khi tiếp nhận và xử lý lại (chủ dự án chốt lại 22/12/2026). Chỉ có khi cha là của mình và chưa bắt đầu; chạy sau khi mọi subtask đã tạo xong.
- **Tiếp nhận nhiều** (tối đa 20 issue cha): mỗi cha một dòng, một subtask. Mặc định: tiêu đề của cha, `Developing`, `To Do`, `2h`, hạn hôm nay, ưu tiên theo cha, giao cho tôi, không có mô tả. Issue cha luôn được chuyển sang `In Developing`, chỉ ghi chú các bước sẽ đi, không có ô chọn. Một dòng lỗi không chặn dòng khác; kết quả chưa rõ thì dừng, kiểm tra lại trên Jira rồi mới làm tiếp.
- "Thêm subtask cùng cha" để trống tiêu đề khi đã có subtask trùng tiêu đề cha. Xử lý lại lần hai thì thành `[Xử lý lại 2]`.
- Dự án bắt buộc thêm trường mà Toolkit không điền được thì báo tên trường và mời tạo trên Jira.

### Chống tạo trùng

1. Hộp tạo ghi nhớ các subtask cha đang có. Trước mỗi lần tạo, máy chủ đọc lại danh sách subtask **từ chính issue cha** (không qua tìm kiếm, vì chỉ mục tìm kiếm có thể chậm): có subtask mới, trùng tiêu đề, do chính tài khoản này tạo thì nhận lại nó, không tạo nữa.
2. Jira không trả lời, trả lỗi 5xx hoặc trang lạ: máy chủ đọc lại cha 3 lần trong khoảng 5 giây. Thấy thì tính là đã tạo; không thấy thì ghi "Chưa rõ kết quả", chỉ còn nút **Kiểm tra lại trên Jira**. Chỉ khi Jira xác nhận chưa có mới cho tạo lại.
3. Trình duyệt mất mạng giữa chừng: máy chủ vẫn làm xong việc; trang cũng chuyển sang "Chưa rõ kết quả" như trên.
4. Mỗi issue cha chỉ một lệnh tạo tại một thời điểm, nên bấm hai lần hoặc mở hai cửa sổ không ra hai subtask. Khóa này nằm trong một tiến trình Toolkit.

## 8. Kiến trúc

| Tầng | Việc |
|---|---|
| `Content/js/jira-request-rules.js` (đã có) | Hàm thuần: mốc, mở lại, tab, chip, sắp xếp. Không gọi mạng, không đụng DOM, chạy được cả trong Node để kiểm thử |
| `Services/JiraRequestService.cs` (đã có) | Dựng JQL, đọc, ghép cha và anh em, lịch sử. Tổng log hôm nay dùng lại `GET /Jira/TodayHours` |
| `Services/JiraWorklogService.cs` (đã có) | Kiểm tra, ghi log, đối chiếu khi chưa rõ kết quả, nhật ký |
| `Services/JiraSubtaskService.cs` (đã có) | Đọc màn tạo của dự án, tạo, chuyển trạng thái đầu, chống trùng, nhật ký |
| `Services/JiraTransitionService.cs` (dùng lại) | Đã nhận các bước riêng cho từng issue, không phải sửa hợp đồng |
| `IJiraClient`, `JiraClient`, `FakeJiraClient` | Đã có `GetStatusHistoryAsync`, `GetTimelineAsync` (kèm log), `CreateSubtaskAsync`, `AddWorklogAsync` |
| `Controllers/JiraRequestsController.cs` (đã có) | Mỏng, `JiraOnly`, chống giả mạo; chỉ lệnh đọc và kiểm tra có `[AllowWhenUnlicensed]` |
| `Content/js/jira-move.js`, `Views/Shared/_JiraMoveDialog.cshtml` (đã có) | Đường đi, ô chọn trạng thái, menu chuột phải và hộp xác nhận; màn Quy trình và Yêu cầu dùng chung |
| `Content/js/jira-requests.js`, `Content/css/jira-requests.css` (đã có), `Content/js/jira-subtask.js` với `Views/JiraRequests/_SubtaskDialog.cshtml` (đã có), `Content/js/jira-worklog.js` với `Views/JiraRequests/_LogDialog.cshtml` (đã có) | Màn hình; hộp tạo subtask; hộp log |

Lệnh ghi mới, **chưa chạy thử** trên Jira này:

- `POST /secure/WPCreateWorklogOnIssueWithWorkLogAction.jspa` (biểu mẫu của hộp log WorklogPRO, kèm ô OT; mục 6.4). Đổi ngày 23/12/2026 vì API REST của WorklogPRO trả 403, xem `docs/JIRA_API.md` mục 5
- `POST /rest/api/2/issue/{key}/worklog?adjustEstimate=auto|leave|new&newEstimate=0h` (dự phòng)
- `POST /rest/api/2/issue`

An toàn: mọi chữ từ Jira đều được thoát ký tự (mockup chèn thẳng tiêu đề vào HTML); máy chủ kiểm lại mã issue, độ dài và số dòng; mỗi lần ghi thành công có một dòng nhật ký.

## 9. Các giai đoạn

Mỗi giai đoạn dùng được ngay và dừng lại để chủ dự án xem.

| Giai đoạn | Nội dung | Cỡ | Xong khi |
|---|---|---|---|
| **A. Xem** (xong 22/12/2026) | Màn mới, 8 tab, lọc, chi tiết, anh em, lịch sử. Không ghi gì | Lớn | Số đếm khớp với JQL chạy tay trên Jira thật; đúng công thức ở 4.2 |
| **B. Chuyển trạng thái** (xong 22/12/2026) | Tách `jira-move.js`; chuyển từng dòng, hàng loạt; đẩy cha | Vừa | Màn Quy trình chạy như cũ; trạng thái trộn lẫn đi đúng đường riêng |
| **C. Tạo subtask** (xong 22/12/2026, chờ chủ dự án tạo thử) | Tiếp nhận, xử lý lại, thêm cùng cha, tách nhiều subtask | Vừa | Tạo trên issue test; mất mạng không tạo trùng |
| **D. Log** (xong 22/12/2026) | Bảng log, luồng gộp, tiến độ 8 giờ, chống trùng | Lớn | Log trên issue test; lỗi giữa chừng không để `Done` thiếu log |
| **E. Hoàn thiện** (xong 22/12/2026, chờ chủ dự án thử) | Chia giờ còn thiếu, gợi ý theo workflow, nhắc bước tiếp theo, thêm subtask khác vào bảng log, xóa log vừa ghi | Vừa | Chọn từng mục |

Thứ tự này đưa phần xem lên trước để kiểm quy tắc trên dữ liệu thật trước khi cho phép ghi.

### Kết quả giai đoạn A trên Jira thật (22/12/2026, chỉ `GET`)

Chạy dịch vụ và quy tắc thật của màn hình trong một console tạm ngoài repo, rồi đếm độc lập bằng truy vấn riêng: **hai cách ra cùng số**.

| Khoảng | Tất cả | Chờ tiếp nhận | Đã tiếp nhận | Đang xử lý | Đã hoàn tất | Chưa hoàn tất | Đã mở lại | Hôm nay |
|---|---|---|---|---|---|---|---|---|
| 30 ngày | 127 | 19 | 19 | 1 | 80 | 8 | 0 | 8 |
| 90 ngày | 310 | 19 | 19 | 1 | 259 | 12 | 0 | 8 |

- Đọc dữ liệu mất khoảng 1,7 giây (30 ngày) và 2,9 giây (90 ngày).
- Có danh mục Workflow hay không thì số vẫn như nhau trên dữ liệu hiện tại; danh sách tên dự phòng đủ dùng khi chưa đồng bộ.
- "Đã mở lại" chưa có trường hợp thật nào, mới kiểm bằng dữ liệu giả và kiểm thử tự động.
- Console đọc bằng `GET`; app tìm bằng `POST /rest/api/2/search` như màn Quy trình (cùng JQL, không đổi dữ liệu).

### Kết quả giai đoạn B (22/12/2026)

- **Màn Quy trình không đổi:** chạy cùng một kịch bản trên bản trước và bản sau khi tách (chi tiết, menu, phím, nhiều bước, chọn nhiều, Kanban); chữ và ảnh chỉ khác giờ đồng hồ.
- **Jira thật**, trên issue test chủ dự án chỉ định, đúng 3 lần ghi: subtask `In Progress` → `Done`; Story `In Developing` → `Review Code` → `Ready To Test`. Đọc lại đúng cả ba; dòng tự sang "Chưa hoàn tất", rồi "Đã hoàn tất" sau khi đẩy cha.
- **Không quay lại được:** Jira không còn cho subtask đã `Done` bước nào, và Story ở `Ready To Test` chỉ còn `Start testing`. Giai đoạn D phải ghi log xong rồi mới chuyển `Done`.
- Chưa thử trên Jira thật: chuyển nhiều việc một lần, bước đòi Kết quả xử lý.
- Khác mục 5.3: chưa có nút Xử lý với 3 tùy chọn, vì hai tùy chọn còn lại (tạo subtask, log) thuộc giai đoạn C và D; hiện là thanh chọn trạng thái như màn Quy trình. Trên điện thoại chuyển trạng thái từ chi tiết, không có nút "…".

### Kết quả giai đoạn C (22/12/2026)

- **Jira thật, chỉ `GET`:** đọc được màn tạo của cả 11 dự án đang có việc chờ tiếp nhận, dưới 0,1 giây mỗi issue; không dự án nào đòi thêm trường.
- **Lệnh tạo chưa chạy trên Jira thật.** `JiraClient` thật được thử với một máy chủ giả trên máy: đúng nội dung gửi, tạo xong thì chuyển `In Progress`; lỗi 400, 403, 502, rớt kết nối, trang đăng nhập thay cho câu trả lời, Jira tắt hẳn sau khi tạo. Không trường hợp nào ra hai subtask.
- **Dữ liệu giả:** thêm chữ `[refuse]`, `[lost]`, `[late]`, `[gone]`, `[stuck]` vào tiêu đề để xem từng tình huống (`FakeJiraClient.Subtasks.cs`).
- Chưa thử: chế độ Desktop.

**Chủ dự án tự thử trên Jira thật** (tạo rồi thì Toolkit không xóa được, nên chọn yêu cầu bạn thật sự sắp làm):

1. Tab "Chờ tiếp nhận", chọn một yêu cầu, bấm **Tiếp nhận**. Kiểm tiêu đề, Sub-task Type, hạn, ưu tiên; nhập ước tính; để tắt ô chuyển issue cha; bấm tạo.
2. Mở subtask trên Jira: đúng cha, người thực hiện là bạn, `In Progress`, đủ các trường, tiếng Việt có dấu không lỗi.
3. Dòng rời "Chờ tiếp nhận" sang "Đang xử lý"; bấm Làm mới vẫn đúng. Trang Hoạt động có một dòng tạo và một dòng chuyển trạng thái (bản Web không lưu nhật ký).
4. Với yêu cầu thứ hai, bật ô chuyển issue cha: cha đi qua đủ các bước ghi trong hộp.
5. Tách hai dòng thành hai subtask, trạng thái ban đầu `To Do`.

### Kết quả giai đoạn D (22/12/2026)

- **Jira thật, chỉ `GET`:** đọc đúng log của 4 ngày (8 giờ mỗi ngày làm việc) và giờ của 8 subtask, dưới 0,2 giây mỗi lần; nhận ra ô "Over Time?" và giới hạn lùi 1 ngày.
- **Lệnh ghi log chưa chạy trên Jira thật.** `JiraClient` thật được thử với một máy chủ giả trên máy: có và không có WorklogPRO, WorklogPRO lỗi, ô OT không được lưu, 400, 403, 502, rớt kết nối, trả 200 mà không tạo log, Jira tắt hẳn sau khi ghi. Không trường hợp nào ra hai log.
- **Dữ liệu giả:** thêm chữ `[refuse]`, `[lost]`, `[late]`, `[gone]`, `[noot]` vào nội dung log để xem từng tình huống (`FakeJiraClient.Worklogs.cs`).
- Kết quả xử lý (resolution) được hỏi trước khi ghi nếu bước chuyển cần, để không có log mà kẹt ở bước `Done`.
- Chưa thử: chế độ Desktop.

**Chủ dự án tự thử trên Jira thật** (dùng subtask của mình; log sai thì xóa trong tab Work Log của issue):

1. Chọn một subtask đang làm, bấm **Log giờ** (phím `L`), nhập thời gian, để "Giữ nguyên trạng thái", bấm ghi. Trên Jira: đúng giờ bắt đầu, thời gian, nội dung có dấu, ước tính còn lại giảm.
2. Log thêm một lần có đánh dấu **OT**. Mở log bằng WorklogPRO: ô "Over Time?" phải được đánh dấu. Toolkit báo ngay nếu Jira không lưu ô này; khi đó gửi lại đúng dòng báo để sửa giá trị gửi đi.
3. Chọn `Done` cho một subtask sắp xong: hộp log mở ra, nhập giờ, bấm "Ghi log và chuyển sang Done". Trên Jira: log có trước, rồi mới `Done`.
4. Log cho ngày cách đây hơn 1 ngày: từ giai đoạn E Toolkit chặn và ghi rõ ngày sớm nhất được log.
5. Đánh dấu hai, ba subtask, bấm **Log giờ**: giờ bắt đầu nối tiếp nhau, bỏ qua giờ nghỉ trưa.

### Kết quả giai đoạn E (22/12/2026)

| Mục | Cách làm |
|---|---|
| Giới hạn ngày | Chọn ngày quá giới hạn là báo ngay dưới ô Ngày và không cho ghi; máy chủ kiểm lại trước khi gửi. Giới hạn và vai trò được miễn đọc từ WorklogPRO theo từng dự án; không đọc được thì để Jira quyết định |
| Điền sẵn thời gian (23/12/2026, chủ dự án yêu cầu) | Mở hộp Log giờ là Thời gian làm có sẵn ước tính; đã log một phần thì là phần còn lại; chưa ước tính, đã dùng hết hoặc trên 24h thì để trống (`rules.suggestedTime`). Người dùng sửa trước khi ghi |
| Chia giờ còn thiếu | Nút trên dòng tổng của ngày, khi có từ 2 dòng trống hoặc còn giữ giờ điền sẵn. Theo ước tính còn lại (không có thì theo ước tính, không có nữa thì tính như mức trung bình), từng 15 phút, tổng luôn khớp. Chỉ điền dòng trống |
| Gợi ý giờ đã làm | Giờ làm việc trong ngày đã chọn mà subtask ở trạng thái đang xử lý (không tính trạng thái chờ), trừ giờ đã log. Chỉ điền khi bấm |
| Nhắc bước tiếp theo | Ước tính còn lại bằng 0 thì hỏi chuyển `Done`; mọi subtask của cha đã xong thì gợi ý chuyển cha. Cả hai đi qua hộp xác nhận thường |
| Thêm subtask khác | Ô tìm ở cuối danh sách, bỏ dòng bằng nút `x`. Dòng thêm vào giữ nguyên trạng thái cho tới khi được chọn trạng thái |
| Xóa log vừa ghi | Ngay ở phần kết quả, hỏi lại một lần. Chỉ xóa log của chính mình và chưa bị sửa; đọc lại để chắc là đã mất; trả ước tính còn lại về như trước khi log. Trạng thái không đổi lại |

### Đổi hạn theo ngày log và đồng bộ issue cha (24/12/2026, chủ dự án yêu cầu)

Khảo sát Jira thật, chỉ đọc: 873 issue cha của 1.008 subtask chủ dự án làm trong 12 tháng, xem ai được giao và lịch sử thay đổi.

| Loại issue cha | Số issue | Đang giao cho chủ dự án | Tự chuyển trạng thái | Tự đổi hạn | Đồng bộ mặc định |
|---|---|---|---|---|---|
| Story | 643 | 422 | 529 | 44 | Có |
| Task | 141 | 33 | 33 | 1 | Có, khi được giao |
| Epic | 55 | 0 | 2 | 0 | Không |
| Build Release | 25 | 5 | 2 | 0 | Không |
| Support | 6 | 2 | 2 | 0 | Có, khi được giao |
| Bug | 3 | 3 | 3 | 0 | Có |

- Bug after release, Enhancement, Improvement, New Feature chưa có dữ liệu trong 12 tháng; mặc định có, vì cùng kiểu việc với Bug và Story. WBS mặc định không.
- Ô "Đồng bộ issue cha" chỉ đánh dấu sẵn khi issue **thuộc loại đã chọn và đang giao cho mình**. Danh sách loại nằm ở màn Danh mục, phần Thiết lập (`JiraCatalogSettings.ParentSyncTypes`, mặc định `JiraRules.DefaultParentSyncTypes`); tự đánh dấu hay bỏ được trong từng lần log.
- Hạn issue cha (`rules.parentDueAfter`): ngày log muộn nhất, hoặc hạn muộn nhất của subtask còn mở. Chỉ lùi về ngày sớm hơn khi hạn subtask có đổi và không còn subtask nào mở. Khác màn Lập lịch (không bao giờ lùi) theo yêu cầu "về đúng ngày log".
- Thứ tự ghi: log, hạn subtask, trạng thái subtask, rồi hạn và trạng thái issue cha khi mọi subtask trong cụm đã ghi xong. Hạn ghi qua `POST /JiraSchedule/Save`: đọc trước, hạn trên Jira khác lúc mở hộp thì không ghi đè.
- Đổi hạn không được thì vẫn chuyển trạng thái và báo lý do; subtask đã xong thì không đổi hạn nữa.

### Sắp xếp lại hộp Log giờ và Chuyển trạng thái (24/12/2026, chủ dự án yêu cầu)

| Mục | Cách làm |
|---|---|
| Chia cụm | Mỗi issue cha một cụm: đầu cụm là issue, bên dưới là subtask của nó. Hai hộp thoại dùng chung `clusters`, `clusterHtml`, `parentsPanel` của `jira-move.js` |
| Trạng thái | Mỗi subtask một ô chọn riêng, issue cha có ô chọn khi được đánh dấu đồng bộ (trước đây chỉ hiện khi subtask sắp `Done`). Không tự chọn gì; issue ghi sau cùng và chỉ khi các subtask trong cụm đã ghi xong |
| Nội dung | Điền sẵn tiêu đề subtask, nằm riêng một dòng bên dưới. Bỏ nút "Dùng tiêu đề" |
| Thời gian | Nút cố định 30m, 1h, 2h, 4h, 8h; giờ gợi ý chỉ hiện số giờ, lý do nằm ở tooltip |
| Trùng giờ | Trước đây cảnh báo ghi mã của dòng đang nhập, dễ hiểu nhầm là việc đó trùng với chính nó. Nay ghi log bị trùng, khung giờ và giờ trống kế tiếp (`rules.clashes`) |

- **Jira thật, chỉ `GET`:** đọc được giới hạn 1 ngày cho cả 8 issue. **Lệnh xóa log chưa chạy trên Jira thật**; `JiraClient` thật đã thử với máy chủ giả trên máy (400, 403, 502, rớt kết nối, Jira tắt sau khi xóa, log bị sửa, log của người khác).
- **Dữ liệu giả:** nội dung log có `[keep]` thì Jira từ chối xóa, `[slow]` thì xóa được nhưng không trả lời; các issue `DNTUM` được miễn giới hạn ngày.
- Đã bỏ cảnh báo giới hạn ngày cũ (chỉ nhắc, không chặn). Chưa thử: chế độ Desktop.

**Chủ dự án tự thử:**

1. Chọn ngày cách đây 2 ngày: báo lỗi dưới ô Ngày, bấm ghi không gửi gì.
2. Đánh dấu 2 subtask, bấm **Chia … còn thiếu**, sửa lại nếu cần rồi ghi.
3. Log một lượt ngắn, bấm **Xóa log**: trên Jira log mất và ước tính còn lại về như cũ.
4. Log hết ước tính của một subtask: hộp kết quả hỏi có chuyển `Done` không.

### Chỉnh theo góp ý của chủ dự án (22/12/2026)

- Mặc định khi tiếp nhận đổi thành `To Do` và chuyển issue cha sang `In Developing`; thêm tiếp nhận nhiều (mục 7).
- Ô "Ẩn việc đã xong", mặc định bật và được nhớ: ẩn tab "Đã hoàn tất", việc đã xong và việc bị từ chối. Bỏ chọn thì hiện lại, kèm ô chọn 30 / 60 / 90 ngày. "Chưa hoàn tất" và "Đã mở lại" luôn hiện vì vẫn còn việc phải làm.
- Mọi ô chọn của màn hình dùng Kendo ComboBox.
- Hộp log xếp lại theo lưới chung cho phần đầu và từng dòng; đã đo độ thẳng hàng từ 390 đến 1440px, nền sáng và tối.
- Mới kiểm bằng dữ liệu giả; **tiếp nhận nhiều chưa chạy trên Jira thật**.

### Bổ sung theo yêu cầu của chủ dự án (23/12/2026)

- Tab **Cần bổ sung** (`missing`, trùng với các tab khác như "Ngày hôm nay"): issue cha đã xong, hoặc chưa xong nhưng đã qua "Ready To Test", mà không có subtask của mình; subtask không bị từ chối mà chưa có giờ log nào khi chính nó hoặc issue cha đã xong. Số liệu Jira thật 30 ngày (`GET`): 5/95 issue cha đã xong không có subtask của chủ dự án, 1/93 subtask đã xong chưa log. Dòng issue cha chỉ nằm ở tab này.
- Khi subtask sang `Done`, hộp log và hộp chuyển trạng thái cho chọn trạng thái mới của issue cha (`parentsPanel` trong `jira-move.js`, `POST /JiraWorkflow/Parents` đếm subtask của mọi người). Không chọn sẵn; ghi sau cùng, chỉ khi các subtask của nó trong hộp đều xong.
- Hộp log có "Mỗi subtask một ngày". Mã issue ở mọi nơi mở Jira.

### Chi tiết issue, tệp đính kèm, bình luận (25/12/2026, chủ dự án yêu cầu)

- Trước đó Toolkit không đọc danh sách tệp: trong 124 tệp của 100 issue gần nhất, 67 tệp không được nhắc trong mô tả nên không hiện ra. 304/349 tệp là ảnh; PDF bị Jira bắt tải về.
- Tệp đi qua `GET /JiraIssue/File?id=` bằng phiên Jira của chính người dùng, không lưu ở máy chủ. Chỉ ảnh, PDF, video, âm thanh được trình duyệt hiện trực tiếp (`JiraFileTypes`).
- Số bình luận và số tệp ở danh sách đọc sau (`POST /JiraRequests/Marks`), vì gộp vào lần đọc danh sách làm Jira chậm nhiều lần.
- Viết bình luận và đính kèm (`JiraIssueService`): hỏi xác nhận, gửi một lần, mất trả lời thì đọc lại Jira. **Chưa ghi thử trên Jira thật**; khi thử cần một bình luận, một ảnh dán và một tệp tên tiếng Việt có dấu trên issue test.

## 10. Kiểm thử và nghiệm thu

- **Kiểm thử tự động:** phân loại đã có ở `tests/js` (`node --test tests/js/jira-request-rules.test.js`, dùng bộ test sẵn của Node, không thêm thư viện). Đọc thời lượng, nối giờ, trùng giờ cũng nằm trong bộ này. Phần chống ghi trùng ở máy chủ đã thử bằng một chương trình tạm ngoài repo; `tests/ToolboxWeb.Tests` vẫn chỉ có README, nên chưa có kiểm thử tự động cho phần đó (đề xuất xUnit, Apache-2.0, không phát hành kèm app).
- **Dữ liệu giả** phủ đủ 8 tab: mở lại, xử lý lại rồi, cha của người khác, cha là Epic, không có hạn, `Rejected`, log lỗi, hết thời gian chờ.
- **Giao diện:** thêm `/requests.html` vào `tests/ui/pages.spec.js`; 1440px và 390px, sáng và tối, không lỗi console, không cuộn ngang.
- **Jira thật:** đọc thì chạy ngay; ghi chỉ trên issue test ở Q6, mỗi thao tác được duyệt trước.
- **Tài liệu:** `AGENTS.md`, `FEATURE_INVENTORY.md`, `GLOSSARY.md`, `JIRA_API.md`, hai tệp ngôn ngữ, bộ icon Lucide.

## 11. Rủi ro

| Rủi ro | Mức | Giảm thiểu |
|---|---|---|
| Log hoặc subtask bị ghi trùng | Cao | Mục 6.5; kiểm bằng cách giả lập hết thời gian chờ |
| WorklogPRO nhận lệnh nhưng không tạo log, hoặc thiếu ô OT | Cao | Chủ dự án thử trước khi dùng thật; luôn đọc lại log sau khi ghi (mục 6.4) |
| Đẩy cha làm bỏ qua review | Cao | Hiện đủ bước, xác nhận riêng |
| Tách `jira-move.js` làm hỏng màn Quy trình | Vừa | Tách trước, chạy lại kiểm tra giao diện, rồi mới thêm tính năng |
| Workflow của dự án không đọc được | Vừa | Nguồn `inferred`, danh sách tên dự phòng, bước chuyển đọc trực tiếp |
| Ghi nhiều issue gửi nhiều email | Vừa | Ghi rõ số issue sẽ thay đổi trước khi xác nhận |
