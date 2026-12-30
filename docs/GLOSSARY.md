# Bảng thuật ngữ

Dùng khi viết hoặc dịch chữ hiển thị (`Localization/vi-VN.json`, `en-US.json`). Quy tắc của `AGENTS.md`: không trộn hai thứ tiếng trong một nhãn. Các từ ở mục "Giữ nguyên" là **tên riêng của công cụ**, không tính là trộn tiếng.

Chốt ngày 21/10/2026 ở bước 4.1. Chủ dự án đổi được; khi đổi thì sửa cả bảng này và các khóa ngôn ngữ.

## Jira

### Giữ nguyên (tên trong Jira)

| Từ | Ghi chú | Ví dụ tiếng Việt |
|---|---|---|
| issue | Công việc cha trong Jira | "Mã issue", "Issue cha", "Issue giao cho tôi" |
| subtask | Việc con của một issue | "Danh sách subtask", "Mã subtask" |
| JQL | Ngôn ngữ truy vấn của Jira | "Bật JQL nâng cao" |
| log | Ghi giờ làm vào Jira (worklog) | "Số giờ đã log", "Ngày đã log" |
| Sub-task Type | Trường tùy chỉnh: loại công việc của subtask (Developing, Meeting…) | "Cột Sub-task Type", "Giờ đã log theo loại công việc" |
| Epic | Nhóm issue lớn (hợp đồng, phân hệ) | "Bên trong Epic", "Epic con" |
| Epic Link | Trường nối issue vào Epic | "không có trường Epic Link" |
| Version | Phiên bản (đợt phát hành) của dự án | "Dự án lấy Version" |

Tên trạng thái lấy từ Jira ("To Do", "In Progress", "Done"…) giữ nguyên và đặt trong ngoặc kép khi nằm trong câu.

### Việt hóa

| Tiếng Anh | Tiếng Việt |
|---|---|
| Status | Trạng thái |
| Due date | Hạn |
| Estimate | Ước tính |
| Logged / Log time | Đã log |
| Late work log | Log giờ trễ (ghi sau ngày làm) |
| To log / All logged (Schedule) | Chờ log / Đã log đủ |
| Fill the day (Schedule) | Bổ sung giờ |
| Summary | Tiêu đề |
| Assignee | Người thực hiện |
| Reporter | Người báo cáo |
| Project | Dự án |
| Type | Loại |
| Parent | Issue cha |
| Filter (saved filter) | Bộ lọc (bộ lọc đã lưu) |
| Current user / current Jira user | Bạn, tôi ("Issue giao cho tôi") |
| Jira session | Phiên đăng nhập Jira |
| Board | Bảng việc |
| Catalog (reference data synced from Jira) | Danh mục |
| Sync | Đồng bộ |
| Priority | Độ ưu tiên |
| Schedule (screen) | Lập lịch |
| Auto-schedule | Xếp tự động |
| Make room (reschedule after extra work) | Dồn lịch |
| Project tree (screen) | Cây dự án |
| Branch (of the project tree) | Nhánh |
| Pin (the branch a project opens with) | Ghim (nhánh mở mặc định) |
| Issue links | Liên kết công việc |
| Not planned | Chưa phân bổ |
| Open / Locked (switch of a day's lock) | Mở / Khóa |
| Task management (dashboard) | Quản lý công việc |
| Issue search | Tìm kiếm issue |
| Quick search | Tìm nhanh |
| Daily / Follow / Support (menu sections) | Hằng ngày / Theo dõi / Hỗ trợ |
| Day off | Ngày nghỉ |
| Resolution | Kết quả xử lý |
| Status category | Nhóm trạng thái (chưa làm / đang làm / xong) |
| Waiting status | Trạng thái chờ |

## Công cụ DB (So sánh cấu trúc DB, Bắt câu lệnh SQL)

Người dùng là lập trình viên, nên tên đối tượng của SQL Server **giữ nguyên tiếng Anh**: Database, Schema, Table, View, Stored procedure, Function, Trigger, Index, Collation, Identity, Full-text, Script, User, Role. Phần còn lại của câu viết tiếng Việt.

## AI

Giữ nguyên: AI, model, token, prompt, MCP (tên chung của lĩnh vực).

| Tiếng Anh | Tiếng Việt |
|---|---|
| AI connection | Kết nối AI |
| API key | Khóa API |
| Effort | Mức suy nghĩ |
| Request (to an AI service) | Lượt |
| Masked | Đã che |
| Suggested hours | Gợi ý giờ |
| Confidence | Độ tin cậy |
| Preview | Xem trước |
| Agent CLI | Chương trình AI trên máy |
| MCP client, AI app that asks Toolkit | Ứng dụng AI |
| Access token (MCP) | Mã truy cập |
| Jira assistant | Trợ lý Jira |
| Conversation (assistant) | Cuộc hỏi |
| Source code | Mã nguồn, source |
| On your plan | Theo gói của bạn |

## Điều phối AI

| Tiếng Anh | Tiếng Việt |
|---|---|
| AI work | Điều phối AI |
| Work folder | Thư mục làm việc |
| Issue files (dossier trong code) | Hồ sơ |
| Decision (`DEC`, `MAP`) | Quyết định |
| Scope | Phạm vi |
| In scope / Out of scope | Trong phạm vi / Ngoài phạm vi |
| Changes | Thay đổi |
| Checks, Verify | Kiểm chứng |
| Manual test | Test tay |
| Behind Jira | Lệch với Jira |
| Not started | Chưa bắt đầu |
| Mark done / Open again | Chốt xong / Mở lại |
| Extra prompt | Prompt thêm |
| Batch (of steps) | Cụm |
| Role (sub-agent trong code) | Vai |
| Copy of an issue (worktree trong code) | Bản riêng |
| Ask the AI back | Hỏi lại AI |
| Say what to change | Góp ý, cho AI sửa lại |
| Ready to go on | Sẵn sàng bước tiếp |
| Agree / Agree and add / Another way / Not applicable | Đồng ý / Đồng ý, bổ sung / Làm khác / Không áp dụng |
| Settled (decision) | Đã chốt |
| Copy from before a write, Restore | Bản cũ trước khi ghi, Khôi phục |
| Connect / Disconnect Claude Code (hook trong code) | Nối / Ngắt kết nối Claude Code |
| Session, Turn | Phiên, Lượt |
| Signal | Tín hiệu |
| Give the AI work, Run (một bước) | Giao việc cho AI, Lượt chạy |
| Queue | Hàng đợi |
| Approve, write code | Duyệt, viết code |
| Allow / Refuse | Cho phép / Từ chối |
| Workflow (Docs-as-State, Six steps, Three steps) | Quy trình (Docs-as-State, Quy trình 6 bước, Quy trình 3 bước) |
| By itself (một lượt chạy) | Tự chạy |
| Work it out again, Let the AI fix it | Làm lại hướng, Cho AI sửa tiếp |
| Compare | So sánh |

## Tệp & Thư mục

| Tiếng Anh | Tiếng Việt |
|---|---|
| Root folder | Thư mục gốc |
| Tree | Cây thư mục |
| Read-only | Chỉ đọc |
| Recycle Bin | Thùng rác |
| Encoding | Mã hóa ký tự |
| Line ending (CRLF/LF) | Kiểu xuống dòng |
| Open with the default program | Mở bằng chương trình mặc định |
| Show in Explorer | Hiện trong Explorer |
| Pin / Pinned | Ghim / Đã ghim |
| Table of contents | Mục lục |
| Trash (Toolkit's) | Thùng rác của Toolkit |

## Chung

| Không dùng | Dùng |
|---|---|
| source, bundle, input file, file rác, grid (trong chữ cho người dùng) | mô tả việc người dùng thấy: "tệp", "bảng", "chưa lưu" |
| Save khi chưa lưu gì | Áp dụng |
| Density, mật độ (trong chữ cho người dùng) | Khoảng cách dòng: Gọn / Thoáng |
| Task (cho việc cá nhân) | Việc cần làm |

## Định dạng

Theo `DESIGN_DECISIONS.md` 2.I: `vi-VN` dùng `dd/MM/yyyy`, `HH:mm`, `17,5`, giờ `17,5h`; `en-US` dùng `MM/dd/yyyy`, `h:mm AM`, `17.5`. Phía server dùng `Extensions/DisplayFormatExtensions.cs`, phía trình duyệt dùng `Toolbox.format` (`Content/js/format.js`). Múi giờ hiển thị là `App:TimeZone` (mặc định `Asia/Ho_Chi_Minh`, xem `Infrastructure/Time/AppClock.cs`).
