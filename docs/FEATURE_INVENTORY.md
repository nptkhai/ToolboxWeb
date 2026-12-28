# Danh mục chức năng và đề xuất nâng cấp

Rà ngày 23/10/2026, trên nhánh `claude/relaxed-goodall-e9palp` (đã gồm Giai đoạn 0–5 và phần đã làm của Giai đoạn 6 trong `docs/UI_UX_REVIEW.md`).

File này để chủ dự án đánh giá những gì đang có và chọn việc làm tiếp. Sau khi bạn điền và push lên, mình sẽ đọc, đánh giá lại và đề xuất cách chia giai đoạn ở mục cuối.

## Cách điền

**Bảng "Chức năng đang có"** của mỗi màn hình:

| Cột | Điền gì |
|---|---|
| Đánh giá | Một trong: `Tốt` · `Cần sửa` · `Bỏ` · `Chưa dùng` |
| Ghi chú của bạn | Tự do: chỗ chưa ưng, lỗi gặp phải, cách bạn muốn nó chạy |

**Bảng "Đề xuất"** của mỗi màn hình:

| Cột | Điền gì |
|---|---|
| Chọn | `x` nếu muốn làm; để trống nếu không |
| Ưu tiên | `1` làm sớm · `2` làm sau · `3` khi rảnh |
| Ghi chú của bạn | Muốn khác đi thế nào, hoặc vì sao không làm |
| Công sức | Mình ước lượng trước: `S` nhỏ (ít file, không đổi dữ liệu) · `M` vừa (nhiều file hoặc cần migration) · `L` lớn (tính năng mới nhiều phần, hoặc ghi lên hệ thống ngoài như Jira/SQL Server) |

Mỗi màn hình còn có mục **"Đề xuất thêm của bạn"** để ghi ý mới, ngoài các dòng mình liệt kê.

Lưu ý:
- Giữ nguyên mã từng dòng (ví dụ `TODO-03`, `TODO-P02`) để mình đối chiếu khi đọc lại. Ý mới của bạn không cần mã, mình sẽ đặt sau.
- Mục **"Đã biết / chưa kiểm tra"** dưới mỗi màn hình lấy từ `docs/UI_UX_REVIEW.md`, để bạn xác nhận còn đúng hay không.

## Mục lục

1. [Khung app và phần dùng chung](#1-khung-app-và-phần-dùng-chung-app)
2. [Tổng quan](#2-tổng-quan-dash)
3. [Lịch sử hoạt động](#3-lịch-sử-hoạt-động-act)
4. [Ghi chú](#4-ghi-chú-note)
5. [Việc cần làm](#5-việc-cần-làm-todo)
6. [Hẹn giờ tập trung](#6-hẹn-giờ-tập-trung-focus)
7. [Liên kết nhanh](#7-liên-kết-nhanh-link)
8. [Không gian prompt](#8-không-gian-prompt-prompt)
9. [Jira Dashboard](#9-jira-dashboard-jdash)
10. [Tìm kiếm issue](#10-tìm-kiếm-issue-jsearch)
11. [Quản lý công việc](#11-quản-lý-công-việc-jtoday)
12. [Công việc Jira – Sắp xếp tự động](#12-công-việc-jira--sắp-xếp-tự-động-jauto)
12a. [Danh mục Jira](#12a-danh-mục-jira-jcat)
13. [So sánh nội dung](#13-so-sánh-nội-dung-diff)
14. [Thử code web](#14-thử-code-web-play)
14a. [Tệp & Thư mục](#14a-tệp--thư-mục-files)
15. [So sánh cấu trúc DB](#15-so-sánh-cấu-trúc-db-scmp)
16. [Bắt câu lệnh SQL](#16-bắt-câu-lệnh-sql-sqlp)
17. [Tài khoản](#17-tài-khoản-acc)
18. [Trang dành cho người phát triển](#18-trang-dành-cho-người-phát-triển-dev)
19. [Màn hình hoặc công cụ mới](#19-màn-hình-hoặc-công-cụ-mới-new)
20. [Đề xuất thêm của bạn (chung)](#20-đề-xuất-thêm-của-bạn-chung)
21. [Tổng hợp và chia giai đoạn](#21-tổng-hợp-và-chia-giai-đoạn)

## Bản đồ màn hình

| Màn hình | Đường dẫn | Nhóm menu | Ai thấy | Phím đi tới |
|---|---|---|---|---|
| Thống kê | `/statistics.html` (link cũ `/jira-dashboard.html` tự chuyển) | JIRA | Đăng nhập bằng Jira | G J |
| Quản lý công việc (hôm nay làm gì) | `/tasks.html` (link cũ `/jira-worklist.html` tự chuyển) | JIRA | Đăng nhập bằng Jira, cả bản Web | G W |
| Tìm kiếm issue | `/search.html` | Không nằm ở menu; mở từ Ctrl+K hoặc Quản lý công việc | Đăng nhập bằng Jira, cả bản Web | G O |
| Yêu cầu (subtask Jira) | `/requests.html` | JIRA | Đăng nhập bằng Jira, cả bản Web | G Y |
| Cây dự án (Epic, issue, subtask) | `/project-tree.html` | JIRA | Đăng nhập bằng Jira, cả bản Web | G B |
| Lập lịch (subtask theo tuần) | `/schedule.html` | JIRA | Đăng nhập bằng Jira, cả bản Web | G K |
| Danh mục | `/catalogs.html` | JIRA | Đăng nhập bằng Jira, cả bản Web | G M |
| Quy trình | `/workflow.html` | JIRA | Đăng nhập bằng Jira, cả bản Web | G R |
| Tổng quan | `/dashboard.html` | CÁ NHÂN | Mọi tài khoản | G D |
| Lịch sử hoạt động | `/activity.html` | (thuộc Tổng quan) | Mọi tài khoản | G A |
| Ghi chú | `/notes.html` | CÁ NHÂN | Mọi tài khoản | G N |
| Việc cần làm | `/checklist.html` | CÁ NHÂN | Mọi tài khoản | G T |
| Hẹn giờ tập trung | `/focus-timer.html` | CÁ NHÂN | Mọi tài khoản | G F |
| Liên kết nhanh | `/quick-links.html` | CÁ NHÂN | Mọi tài khoản | G L |
| Không gian prompt | `/prompt-templates.html` | CÁ NHÂN | Mọi tài khoản | G P |
| So sánh nội dung | `/text-compare.html` | CÔNG CỤ | Mọi tài khoản, cả bản Web | G X |
| Tệp & Thư mục | `/files.html` | CÔNG CỤ | Bản máy tính; trên IIS chỉ tài khoản trong `Files:AllowedUsers` hoặc `Files:AllowedJiraUsers` (tài khoản Jira, kèm địa chỉ Jira); không có ở bản Web | G E |
| Thử code web | `/code-playground.html` | CÔNG CỤ | Mọi tài khoản, cả bản Web | G H |
| So sánh cấu trúc DB | `/schema-compare.html` | CÔNG CỤ | Mọi tài khoản | G S |
| Bắt câu lệnh SQL | `/sql-profiler.html` | CÔNG CỤ | Mọi tài khoản | G Q |
| Bảng mẫu component, Kendo Demo, Tabulator Demo | `/component.html` … | DEV | Chỉ ở môi trường Development | G C |
| Đăng nhập, đăng ký, tài khoản | `/Identity/Account/...` | Menu avatar | — | — |

---

## 1. Khung app và phần dùng chung (APP)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| APP-01 | Sidebar 4 nhóm (JIRA / CÁ NHÂN / CÔNG CỤ / DEV), icon mang màu của nhóm, bấm tên nhóm để thu gọn; nhóm Jira chia Hằng ngày / Theo dõi / Hỗ trợ; đánh dấu trang đang mở; thu gọn còn icon (nhớ lựa chọn, có tooltip); dưới 900px thành ngăn trượt | | |
| APP-02 | Thanh trên cùng 48px: breadcrumb, ô "Tìm hoặc chạy lệnh…" (Ctrl/⌘+K), đồng hồ và ngày theo `App:TimeZone`, thời tiết theo vị trí, ô đếm giờ khi đang tập trung, menu avatar | | |
| APP-03 | Menu avatar: ảnh hoặc chữ viết tắt, đổi giao diện sáng/tối/theo máy, đổi ngôn ngữ Việt/Anh, tài khoản, đăng xuất | | |
| APP-04 | Bảng lệnh Ctrl/⌘+K: nhảy trang, lệnh nhanh (tạo ghi chú/việc/liên kết/prompt, bật/dừng hẹn giờ, giao diện, ngôn ngữ, phím tắt, đăng xuất), tìm trong dữ liệu của mình (ghi chú, việc, liên kết, prompt; không dấu), mục mở gần đây | | |
| APP-05 | Phím tắt chung: `?` xem toàn bộ phím tắt, G rồi một chữ để nhảy trang, gợi ý phím trên nút, dòng phím tắt dưới mỗi trang | | |
| APP-06 | Hai ngôn ngữ Việt/Anh cho toàn bộ giao diện; ngày giờ và số theo ngôn ngữ (`17,5`, `dd/MM/yyyy`) | | |
| APP-07 | Giao diện sáng/tối theo bộ token đã duyệt; lần đầu theo hệ điều hành, sau đó nhớ lựa chọn | | |
| APP-08 | Hình nền thời tiết động: luôn bật ở trang đăng nhập, tùy chọn trong app (mặc định tắt) | | |
| APP-09 | Thông báo nổi (toast), hộp xác nhận chung cho mọi thao tác xóa và ghi lên hệ thống ngoài | | |
| APP-10 | Trạng thái trống / đang tải / lỗi theo một kiểu chung trên mọi danh sách | | |
| APP-11 | File tĩnh được nén và lưu đệm dài (đổi phiên bản thì tự tải bản mới); Kendo chỉ nạp ở trang cần | | |
| APP-12 | Nhật ký hoạt động ghi lại các thao tác quan trọng (tạo, sửa, xóa, hoàn thành, dùng, ghi Jira) | | |
| APP-13 | Sao lưu & đồng bộ (`/backup-sync.html`): bản sao lưu của từng người (tạo, tải, khôi phục, gửi sang máy tính), đồng bộ hai chiều giữa site IIS và bản desktop, bản sao toàn hệ thống trên máy chủ; xem `docs/BACKUP_SYNC.md` | | |
| APP-14 | **Khoảng cách dòng** Gọn (36px) hoặc Thoáng (44px) cho bảng, danh sách và cây; chọn ở Hồ sơ > Hiển thị hoặc bằng Ctrl+K, nhớ theo trình duyệt, áp dụng ngay cho mọi màn hình đang mở | | |
| APP-15 | Ctrl/⌘+K gõ **mã issue** (`ABC-123`): mở trên Cây dự án, mở trên Jira, hoặc tìm ở trang Tìm kiếm | | |
| APP-16 | **Kéo đổi độ rộng danh sách** ở Yêu cầu, Quy trình, Ghi chú, Cây dự án, Tệp & Thư mục: chuột, phím ← →, bấm đúp về mặc định; nhớ theo từng màn hình | | |

### Đã biết / chưa kiểm tra

- Các tùy chọn hiển thị (ẩn panel Tổng quan, hình nền, khoảng cách dòng, độ rộng danh sách, cài đặt hẹn giờ, bộ lọc đã nhớ) chỉ lưu trên từng trình duyệt; đổi máy là mất.
- Phiên Jira nằm trong bộ nhớ của app: khởi động lại app hoặc IIS tái chạy là phải đăng nhập Jira lại.
- Chưa thử trên Safari, Windows/IIS Express, máy Mac thật (phím ⌘).

### Đề xuất chung

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| APP-P01 | **Đã làm 25/12/2026 (APP-13).** **Sao lưu và khôi phục toàn bộ dữ liệu cá nhân** thành một file (ghi chú, việc, liên kết, prompt, phiên tập trung) | Chuyển máy, phòng khi hỏng dữ liệu; hiện chỉ xuất được riêng prompt và liên kết | M | | | |
| APP-P02 | **Lưu tùy chọn theo tài khoản** thay vì theo trình duyệt (ẩn panel, hình nền, cài đặt hẹn giờ, sắp xếp) | Đổi máy hay trình duyệt vẫn giữ cài đặt | M | | | |
| APP-P03 | **Thùng rác chung**: ghi chú, liên kết, prompt xóa mềm và có "Hoàn tác" như việc cần làm | Tránh mất dữ liệu do bấm nhầm | M | | | |
| APP-P04 | **Nhắc việc bằng thông báo trình duyệt**: việc cần làm đến hạn, subtask Jira quá hạn, chưa log đủ giờ cuối ngày | Không phải mở app mới biết | M | | | |
| APP-P05 | **Thẻ (tag) dùng chung** cho ghi chú, việc cần làm, liên kết, prompt; lọc theo thẻ trên từng trang và trong Ctrl+K | Gom mọi thứ của một dự án lại một chỗ | L | | | |
| APP-P06 | **Ngày lễ và ngày nghỉ**: một danh sách dùng chung cho "giờ cần log" (Jira Dashboard, Tổng quan) và Sắp xếp tự động | Số giờ thiếu và lịch đề xuất đúng hơn vào tuần có lễ | M | | | |
| APP-P07 | **Giữ phiên Jira khi app khởi động lại** (lưu mã hóa, có hạn) | Không phải đăng nhập Jira lại sau mỗi lần cập nhật app | M | | | |
| APP-P08 | **Số phiên bản và trang "Có gì mới"** trong menu avatar | Biết bản đang chạy và thay đổi của mỗi lần cập nhật | S | | | |
| APP-P09 | **Đã làm 27/12/2026 (APP-14).** **Mật độ hiển thị** gọn (36px) / thoáng (44px) cho mọi danh sách | Token đã có sẵn cả hai cỡ | S | | | |
| APP-P10 | **Mở issue theo mã đã làm 27/12/2026 (APP-15).** **Thêm lệnh cho Ctrl+K**: mở issue Jira theo mã (gõ `ABC-123`), tìm trong issue Jira, mở kết nối gần đây ở So sánh DB / Bắt SQL | Một ô để đi tới mọi thứ | M | | | |
| APP-P11 | **Kiểm tra tự động trên mỗi PR** (build + `tests/ui`), siết ngưỡng so ảnh (hiện 2% là quá rộng) — mục 6 của GĐ6, đang hoãn | Phát hiện lỗi trước khi merge | M | | | |
| APP-P12 | **Đã làm một phần 27/12/2026:** phần Jira tách khỏi `site.css` (còn ~1.770 dòng), test `css-rules` thay stylelint. **Dọn mã** — mục 5 của GĐ6: tách `site.css` (~2.900 dòng) theo màn hình, tách `Components/Index.cshtml` (~1.700 dòng), thêm stylelint | Sửa nhanh và ít đụng nhau hơn | M | | | |

### Đề xuất thêm của bạn

-
-

---

## 2. Tổng quan (DASH)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| DASH-01 | Lời chào theo buổi kèm tên và ngày hôm nay | | |
| DASH-02 | "Tùy chỉnh": ẩn/hiện từng panel (nhớ trên trình duyệt) | | |
| DASH-03 | Hàng số liệu (mỗi ô là link): việc quá hạn, hạn hôm nay, phút tập trung hôm nay/tuần này, giờ log Jira hôm nay so với 8h (khi có phiên Jira) | | |
| DASH-04 | Panel Việc cần làm: thêm nhanh (tên + hạn hôm nay/không hạn), chia nhóm Quá hạn / Hôm nay / Sắp tới / Chưa có hạn, tích để xong ngay | | |
| DASH-05 | Panel Ghi chú: 5 ghi chú (ghim lên đầu), bấm mở đúng ghi chú, "Ghi chú mới" trong popup | | |
| DASH-06 | Panel Liên kết nhanh dạng ô (ghim trước, rồi mở nhiều) | | |
| DASH-07 | Panel Prompt: sao chép một chạm | | |
| DASH-08 | Panel Tập trung: phút hôm nay/tuần này, nút "Bắt đầu 25 phút" | | |
| DASH-09 | Panel Lịch sử: 5 hoạt động gần nhất, "Xem tất cả" | | |

### Đã biết / chưa kiểm tra

- Bấm liên kết trên ô Tổng quan chưa được đếm lượt mở (trang Liên kết nhanh và Ctrl+K thì có).
- Giờ log Jira hôm nay mới thử với dữ liệu giả.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| DASH-P01 | Đếm lượt mở khi bấm liên kết trên Tổng quan | Số "mở nhiều nhất" đúng hơn | S | | | |
| DASH-P02 | Panel **Jira hôm nay** (tài khoản Jira): subtask hạn hôm nay, quá hạn, giờ còn phải log | Mở app là biết việc Jira cần làm | M | | | |
| DASH-P03 | Kéo thả để đổi thứ tự và độ rộng panel | Mỗi người tự sắp theo thói quen | M | | | |
| DASH-P04 | Panel **Tuần này**: biểu đồ nhỏ 7 ngày (việc xong, phút tập trung, giờ log Jira) | Thấy nhịp làm việc trong tuần | M | | | |
| DASH-P05 | Nút **"Tóm tắt cho daily"**: hôm qua đã làm / hôm nay sẽ làm, lấy từ việc xong, subtask Jira đã log và việc hạn hôm nay; sao chép một chạm | Đỡ mất công soạn báo cáo daily | M | | | |

### Đề xuất thêm của bạn

-

---

## 3. Lịch sử hoạt động (ACT)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| ACT-01 | Danh sách hoạt động (mới nhất trước), 30 dòng mỗi trang | | |
| ACT-02 | Lọc theo loại (ghi chú, việc, liên kết, prompt, phiên tập trung, Jira…) | | |
| ACT-03 | Trạng thái trống | | |

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| ACT-P01 | Lọc theo khoảng ngày và tìm theo nội dung | Tìm lại "hôm đó mình đã sửa gì" | S | | | |
| ACT-P02 | Bấm một dòng để mở đúng mục (nếu còn) | Đi thẳng tới thứ vừa sửa | M | | | |
| ACT-P03 | Gom theo ngày, có tổng số hoạt động mỗi ngày | Dễ đọc hơn danh sách dài | S | | | |
| ACT-P04 | Tự dọn nhật ký cũ hơn N tháng (có cài đặt) | Database không phình mãi | S | | | |

### Đề xuất thêm của bạn

-

---

## 4. Ghi chú (NOTE)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| NOTE-01 | 9 loại ghi chú: Văn bản, JavaScript, CSS, JSON, XML, Liên kết, Máy chủ, Nhóm hỗn hợp, Checklist (mỗi loại một màu) | | |
| NOTE-02 | Ghi chú con: một ghi chú làm nhóm, các ghi chú con cùng loại hoặc mỗi con một loại (nhóm hỗn hợp) | | |
| NOTE-03 | Loại Máy chủ: host, cổng, tài khoản, database, mật khẩu **được mã hóa**; hiện/ẩn, sao chép mật khẩu, sao chép chuỗi kết nối SQL Server; nhiều kết nối trong một nhóm (PROD, UAT…) | | |
| NOTE-04 | Loại Liên kết: nhiều dòng tên + địa chỉ, mở và sao chép từng dòng | | |
| NOTE-05 | Loại Checklist: mỗi dòng có trạng thái (Chưa làm, Đang làm, Chờ duyệt, Đang chờ, Ưu tiên cao, Xong, Bỏ), tiến độ "x/y xong" | | |
| NOTE-06 | Công cụ theo loại: định dạng lại và kiểm tra JSON, kiểm tra XML, sao chép, tải về file | | |
| NOTE-07 | Mô tả, thẻ (nhập cách nhau dấu phẩy), ghim lên đầu | | |
| NOTE-08 | Tìm không phân biệt dấu (cả trong ghi chú con), chip lọc theo loại, sắp xếp Mới sửa / Tên A–Z / Mới tạo (nhớ lựa chọn) | | |
| NOTE-09 | Danh sách bên trái, nội dung bên phải; Ctrl+S để lưu, cảnh báo khi rời trang mà chưa lưu | | |
| NOTE-10 | Phím: ↑ ↓ đi giữa ghi chú, Enter mở, `/` tìm, `N` tạo mới | | |
| NOTE-11 | Xóa có xác nhận (ghi rõ số ghi chú con sẽ bị xóa theo) | | |

### Đã biết / chưa kiểm tra

- Ảnh mốc `tests/ui` của trang chỉ có trạng thái trống; danh sách có dữ liệu được kiểm tra bằng script riêng.
- Xóa ghi chú là xóa hẳn, không hoàn tác được.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| NOTE-P01 | Loại **Markdown** có xem trước | Ghi chú dài có tiêu đề, danh sách, bảng | M | | | |
| NOTE-P02 | **Tô màu cú pháp** cho JS, CSS, JSON, XML (và SQL) | Đọc code dễ hơn; cần thư viện giấy phép BSD/MIT, ghi vào `THIRD-PARTY-NOTICES.md` | M | | | |
| NOTE-P03 | Loại **SQL** có định dạng lại câu lệnh | Hay lưu câu truy vấn | M | | | |
| NOTE-P04 | **Lịch sử phiên bản**: xem và khôi phục bản trước | Lỡ sửa sai vẫn lấy lại được | M | | | |
| NOTE-P05 | **Xóa mềm + Hoàn tác** (xem APP-P03) | Tránh mất ghi chú do bấm nhầm | S | | | |
| NOTE-P06 | Chip **lọc theo thẻ** | Thẻ hiện chỉ dùng được qua ô tìm | S | | | |
| NOTE-P07 | Ghi chú Máy chủ: nút **"Kiểm tra kết nối"** và **"Mở ở So sánh DB / Bắt SQL"** điền sẵn kết nối | Không phải gõ lại kết nối | M | | | |
| NOTE-P08 | Chuyển dòng checklist trong ghi chú thành **Việc cần làm** | Nối ghi chú với danh sách việc | S | | | |
| NOTE-P09 | **Xuất/nhập ghi chú** (JSON, hoặc Markdown cho ghi chú văn bản) | Sao lưu, chuyển máy | M | | | |
| NOTE-P10 | **Đính kèm ảnh/file** vào ghi chú | Lưu ảnh chụp lỗi, file cấu hình | L | | | |

### Đề xuất thêm của bạn

-

---

## 5. Việc cần làm (TODO)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| TODO-01 | Chia nhóm Quá hạn / Hôm nay / Sắp tới / Chưa có hạn / Đã xong; chip lọc có số đếm; tìm không dấu | | |
| TODO-02 | Sắp xếp theo hạn / mới tạo / ưu tiên cao (nhớ lựa chọn) | | |
| TODO-03 | Thêm nhanh ngay trên danh sách (tên + hạn hôm nay/không hạn, Enter) | | |
| TODO-04 | Thêm/sửa trong popup: tên, mô tả, hạn, mức ưu tiên Cao/Thường/Thấp | | |
| TODO-05 | Đổi hạn nhanh trên từng dòng: Hôm nay / Ngày mai / Thứ Hai tuần sau / Bỏ hạn / Chọn ngày | | |
| TODO-06 | "Trễ N ngày", "Xong dd/MM/yyyy", tiến độ "Tuần này: xong X/Y" | | |
| TODO-07 | Xóa mềm và "Hoàn tác" sau khi xóa hoặc đánh dấu xong; xóa hẳn sau một ngày | | |
| TODO-08 | "Dọn việc đã xong" có xác nhận và hoàn tác | | |
| TODO-09 | Chế độ "Chọn nhiều": đánh dấu xong hoặc xóa nhiều việc một lần | | |
| TODO-10 | Phím: ↑ ↓ / J K, X xong, E hoặc Enter sửa, Delete xóa, Space chọn, `/`, `N` | | |
| TODO-11 | Mở từ Ctrl+K thì tô sáng đúng việc | | |

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| TODO-P01 | **Việc lặp lại** (hằng ngày, hằng tuần, ngày X hằng tháng) | Việc định kỳ không phải tạo lại | M | | | |
| TODO-P02 | **Việc con / checklist** trong một việc | Chia việc lớn thành bước nhỏ | M | | | |
| TODO-P03 | **Hạn có giờ** và nhắc trước giờ (xem APP-P04) | Việc có giờ hẹn cụ thể | M | | | |
| TODO-P04 | **Gắn mã issue Jira** vào việc (link mở Jira) | Nối việc cá nhân với subtask | S | | | |
| TODO-P05 | Kéo thả **sắp thứ tự thủ công** trong một nhóm | Tự xếp việc làm trước | M | | | |
| TODO-P06 | **Dự án / danh sách riêng** (nhiều danh sách việc) | Tách việc công ty, việc cá nhân | M | | | |
| TODO-P07 | **Thống kê**: số việc xong theo tuần, việc trễ hạn nhiều nhất | Nhìn lại cách làm việc | S | | | |

### Đề xuất thêm của bạn

-

---

## 6. Hẹn giờ tập trung (FOCUS)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| FOCUS-01 | Đồng hồ chạy trên mọi trang (chuyển trang, tải lại vẫn chạy), ô đếm trên thanh tiêu đề, giờ trên tên tab | | |
| FOCUS-02 | Chu kỳ tập trung → nghỉ ngắn → nghỉ dài (mặc định 25/5/15, nghỉ dài sau 4 phiên), dòng "Phiên 2/4" | | |
| FOCUS-03 | Vòng tiến độ, Bắt đầu / Tạm dừng / Tiếp tục / Dừng (hỏi lưu số phút đã làm hay bỏ) / Đặt lại | | |
| FOCUS-04 | Mức nhanh 15/25/50 phút và ô nhập số phút | | |
| FOCUS-05 | Gắn phiên với một việc cần làm đang mở và ghi chú | | |
| FOCUS-06 | Hết giờ tự lưu phiên; mất kết nối thì giữ lại và tự gửi lại | | |
| FOCUS-07 | Âm báo khoảng 7 giây (bấm hoặc gõ phím để tắt), thông báo trình duyệt nếu cho phép | | |
| FOCUS-08 | Tùy chọn: thời gian nghỉ, số phiên trước nghỉ dài, mục tiêu phút mỗi ngày, âm báo, thông báo | | |
| FOCUS-09 | Số liệu: phút hôm nay/tuần này, thanh mục tiêu ngày, biểu đồ 7 ngày | | |
| FOCUS-10 | Lịch sử 14 ngày theo ngày, sửa ghi chú, xóa (có xác nhận) | | |
| FOCUS-11 | Phím: Space bắt đầu/tạm dừng, R đặt lại | | |

### Đã biết / chưa kiểm tra

- Âm báo và thông báo chưa nghe/thấy trên máy thật.
- Trình duyệt có thể làm chậm bộ đếm ở tab nền, nên việc lưu có thể trễ vài giây.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| FOCUS-P01 | Gắn phiên với **subtask Jira** và **ghi số phút lên Jira** (worklog, có xác nhận) | Tập trung xong là đã log giờ | L | | | |
| FOCUS-P02 | **Tự chuyển** sang nghỉ / phiên kế tiếp (tùy chọn) | Không phải bấm mỗi lần | S | | | |
| FOCUS-P03 | Chọn **âm báo và âm lượng** | Âm báo hợp tai hơn | S | | | |
| FOCUS-P04 | **Thống kê theo tháng và theo việc** (việc nào tốn nhiều phút nhất) | Biết thời gian đi đâu | M | | | |
| FOCUS-P05 | **Mục tiêu tuần** và chuỗi ngày đạt mục tiêu | Tạo thói quen | S | | | |

### Đề xuất thêm của bạn

-

---

## 7. Liên kết nhanh (LINK)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| LINK-01 | Danh sách chia khối "Đã ghim" rồi từng nhóm (có số đếm), "Chưa có nhóm" ở cuối | | |
| LINK-02 | Thêm/sửa trong popup; tự thêm `https://`; báo địa chỉ sai; cảnh báo địa chỉ trùng; tiêu đề trống thì lấy tên miền; ô Nhóm gợi ý nhóm có sẵn | | |
| LINK-03 | Tìm không dấu trên tên, địa chỉ, nhóm; chip theo nhóm; sắp xếp Tự xếp / Tên A–Z / Mở nhiều nhất | | |
| LINK-04 | Đếm số lần mở và lúc mở cuối; sao chép địa chỉ; ghim | | |
| LINK-05 | Kéo thả hoặc Alt + ↑ ↓ để đổi thứ tự trong một khối | | |
| LINK-06 | Nhập file bookmark của Chrome/Edge/Firefox (thư mục thành nhóm, bỏ địa chỉ đã có); xuất ra cùng định dạng | | |
| LINK-07 | Phím: ↑ ↓, Enter mở, C sao chép, E sửa, `/`, `N` | | |

### Đã biết / chưa kiểm tra

- Chưa thử file bookmark thật xuất từ từng trình duyệt (đã thử file mẫu).
- Không tải favicon từ trang ngoài (cố ý, vì quyền riêng tư); mỗi dòng có ô chữ cái đầu.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| LINK-P01 | **Mở cả nhóm** trong các tab mới | Mở bộ trang làm việc buổi sáng một lần | S | | | |
| LINK-P02 | **Ghi chú ngắn** cho từng liên kết (tài khoản dùng, mục đích) | Nhớ link dùng để làm gì | S | | | |
| LINK-P03 | **Kiểm tra link chết** (server thử truy cập, báo link lỗi) | Dọn danh sách cũ | M | | | |
| LINK-P04 | **Favicon lưu nội bộ** (tải một lần, lưu trong app; có thể tắt) | Nhận ra link nhanh hơn; đổi lại app phải gọi ra trang ngoài | M | | | |
| LINK-P05 | **Nhóm lồng nhau** (thư mục con) | Giữ đúng cấu trúc bookmark lớn | M | | | |
| LINK-P06 | Phím **1–9** mở nhanh liên kết ghim thứ 1–9 | Mở link hay dùng không cần chuột | S | | | |

### Đề xuất thêm của bạn

-

---

## 8. Không gian prompt (PROMPT)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| PROMPT-01 | Danh sách theo mẫu chung: số liệu, tìm không dấu, chip theo nhóm (nhóm trống tự ẩn), sắp xếp Tên / Dùng nhiều / Mới dùng | | |
| PROMPT-02 | Tạo/sửa trong popup: tên, nhóm, mô tả, nội dung, biến đầu vào, định dạng đầu ra; đếm ký tự, dòng, biến | | |
| PROMPT-03 | Xem đầy đủ ở panel bên phải | | |
| PROMPT-04 | Sao chép (tự tính một lần dùng); "Điền biến rồi sao chép" có xem trước | | |
| PROMPT-05 | Cảnh báo "Biến lệch" (dùng mà chưa khai báo, hoặc khai báo mà không dùng) | | |
| PROMPT-06 | Ghim, nhân bản, xóa (có xác nhận) | | |
| PROMPT-07 | Xuất toàn bộ ra JSON, nhập lại (bỏ prompt trùng) | | |
| PROMPT-08 | 7 prompt mẫu theo quy ước thiết kế (gồm "Màn hình mới"); **"Khôi phục prompt mẫu"** để thêm prompt thiếu hoặc đưa prompt về bản mẫu mới | | |
| PROMPT-09 | Phím: ↑ ↓, Enter xem, C sao chép, E sửa, `/`, `N` | | |

### Đã biết / chưa kiểm tra

- Tài khoản đang có giữ prompt mẫu cũ cho tới khi bấm "Khôi phục prompt mẫu".
- Chưa thử file JSON không do ToolboxWeb xuất ra.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| PROMPT-P01 | **Nhóm do người dùng tự đặt** (hiện cố định 7 nhóm) | Xếp theo dự án hay công cụ AI | M | | | |
| PROMPT-P02 | **Nhớ giá trị đã điền** cho từng biến ở lần trước | Điền lại nhanh | S | | | |
| PROMPT-P03 | Biến có **giá trị mặc định** hoặc **danh sách chọn** (`{{env: dev, uat, prod}}`) | Ít gõ, ít sai | M | | | |
| PROMPT-P04 | **Lịch sử phiên bản** của prompt | So sánh và lấy lại bản cũ | M | | | |
| PROMPT-P05 | **Xem trước dạng Markdown** của nội dung | Prompt dài dễ đọc hơn | S | | | |
| PROMPT-P06 | **Chia sẻ prompt** cho tài khoản khác trong app | Cả nhóm dùng chung bộ prompt chuẩn | L | | | |

### Đề xuất thêm của bạn

-

---

## 9. Jira Dashboard (JDASH)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| JDASH-01 | Chọn kỳ Ngày / Tuần / Tháng / Năm, nút trước/sau, "Hôm nay"; ô tuần ghi khoảng ngày | | |
| JDASH-10 | Nút **Đồng bộ**: chỉ lúc này mới đọc Jira, lần sau chỉ đọc việc đã đổi, có tiến độ; "Đọc lại từ đầu" trong menu cạnh nút. Mở trang, đổi kỳ, xem danh sách đều dùng số liệu đã lưu | | |
| JDASH-11 | Chọn nhóm dự án tính tiến độ: EMS.MAINT (như bảng đánh giá của Quản lý) hoặc mọi dự án | | |
| JDASH-12 | Ô **Log giờ trễ**: tỉ lệ log ghi sau ngày làm, tách trễ 1 ngày làm việc và từ 2 ngày | | |
| JDASH-04 | Ô **Giờ log trong kỳ**: so với giờ cần log tới hôm nay, "Thiếu Xh" / "Đủ giờ", tăng/giảm so với cùng đoạn kỳ trước | | |
| JDASH-13 | Ô **Đúng hạn**: theo ngày chuyển Done, và theo ngày làm (log cuối không quá hạn) | | |
| JDASH-14 | Ô **Khối lượng** (xong, nhận mới), **Việc đang mở** (quá hạn, thiếu hạn, đang chờ), **Mở lại** (bị trả lại, bị từ chối) | | |
| JDASH-15 | **Tiến độ theo công thức đánh giá** của năm (15 điểm) và **Mất điểm ở đâu**: từng nguyên nhân, số điểm, số việc, điểm nếu sửa | | |
| JDASH-16 | **Việc nên xử lý ngay**: quá hạn, thiếu hạn, chưa chọn loại công việc, ngày thiếu giờ, ngày chưa log | | |
| JDASH-06 | Biểu đồ giờ log theo ngày (Năm: theo tháng), màu theo lúc ghi log, đường 8h, câu tóm tắt "N/M ngày đủ giờ"; bấm một cột để xem các log | | |
| JDASH-17 | **Giờ đã log theo loại công việc**: đúng tỉ lệ, % tổng giờ, tăng/giảm so với kỳ trước, trung bình mỗi subtask | | |
| JDASH-18 | **Ước tính so với thực tế**: bằng, ít hơn, vượt, không có ước tính; trung vị số ngày từ lúc tạo đến lúc Done | | |
| JDASH-19 | Bấm một con số để mở **danh sách** đúng những việc của số đó: chip lọc theo nguyên nhân, xuất Excel, trên điện thoại bấm "+" xem cột bị ẩn | | |

Đã bỏ ngày 25/12/2026: lưới subtask cuối trang và khối JQL (JDASH-07, JDASH-08); các ô JDASH-02, 03, 05 được thay bằng các ô ở trên.

### Đã biết / chưa kiểm tra

- Phần đọc và tính số liệu đã đối chiếu với Jira thật ngày 25/12/2026 (chỉ đọc); giao diện mới kiểm tra với dữ liệu giả, chủ dự án kiểm tra cuối trên Jira thật.
- Ngày lễ chưa được trừ khỏi số giờ cần log, và được đếm là "ngày chưa log giờ nào".
- Chất lượng chỉ đếm, không chấm điểm: công thức đánh giá không nêu mức trừ.
- Bản web giữ số liệu trong bộ nhớ: app khởi động lại thì phải đồng bộ lại.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| JDASH-P02 | Trừ **ngày lễ / nghỉ phép** (xem APP-P06) | "Thiếu Xh" đúng vào tuần có lễ | M | | | |
| JDASH-P03 | **Biểu đồ 2 màu**: phần việc có ước tính và phần hỗ trợ trong cột mỗi ngày (đã đề xuất 23/10, chưa chọn) | Thấy ngày nào bị hỗ trợ chiếm hết | S | | | |
| JDASH-P06 | **Ghi giờ (worklog) lên Jira** ngay từ bảng hoặc biểu đồ (có xác nhận) | Log bù ngày thiếu không cần mở Jira | L | | | |
| JDASH-P07 | **Xu hướng 8 tuần**: giờ log, tỉ lệ hỗ trợ, độ chính xác ước tính | Thấy chiều hướng, không chỉ một kỳ | M | | | |

### Đề xuất thêm của bạn

-

---

## 10. Tìm kiếm issue (JSEARCH)

> Trang riêng `/search.html` từ ngày 26/12/2026, thay tab Tìm kiếm cũ. Không nằm ở menu; mở từ Ctrl+K, phím G rồi O, hoặc nút ở Quản lý công việc.

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| JSEARCH-01 | Một ô tìm nhận mã issue (một hoặc nhiều) hoặc chữ trong tiêu đề và nội dung; công tắc **Thường \| JQL**. Không ô nào bắt buộc | | |
| JSEARCH-02 | Bộ lọc chọn nhiều giá trị: Dự án, Trạng thái, Người xử lý, Người báo cáo, Loại, Sub-task Type, Hạn, Cập nhật; kèm Tất cả / Chưa xong / Đã xong. Danh sách lấy từ Danh mục | | |
| JSEARCH-03 | Mở trang **không tự gọi Jira**, trừ khi địa chỉ có sẵn từ khóa; điều kiện tìm nằm trên địa chỉ nên gửi link cho người khác được | | |
| JSEARCH-04 | **Tìm nhanh** một chạm: Của tôi chưa xong, quá hạn, hạn tuần này, Tôi báo cáo, cập nhật 7 ngày qua | | |
| JSEARCH-05 | **Lưu bộ lọc** (đặt tên, ghim, tối đa 50) và 10 lần tìm gần đây, giữ trong trình duyệt | | |
| JSEARCH-06 | **Chọn cột** (15 cột) và **cách nhóm**: issue cha, người xử lý, trạng thái, dự án, hoặc không nhóm | | |
| JSEARCH-07 | **Log giờ và đổi trạng thái** ngay trên dòng, chỉ với issue của bạn, luôn hỏi lại trước khi ghi | | |
| JSEARCH-08 | Bấm dòng mở chi tiết ở ngăn phải (mô tả, tệp, bình luận như JWF-22) | | |
| JSEARCH-09 | Xuất Excel đúng những cột và dòng đang hiện | | |
| JSEARCH-10 | Điện thoại: mỗi kết quả là một thẻ, bộ lọc thu sau một nút | | |

### Đã biết / chưa kiểm tra

- Mới kiểm bằng dữ liệu Jira giả; chưa thử với Jira thật.
- Tối đa 500 kết quả một lần tìm.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| JSEARCH-P01 | **Đã làm 26/12/2026 (JSEARCH-05).** Lưu bộ lọc trong Toolkit | Bộ lọc hay dùng không phải nhập lại | S | | | |
| JSEARCH-P02 | **Đã làm 26/12/2026 (JSEARCH-06).** Chọn cột hiện/ẩn, nhớ lựa chọn | Mỗi người xem cột mình cần | S | | | |
| JSEARCH-P03 | Lọc thêm theo **sprint, epic, nhãn (label), ưu tiên** | Tìm sát hơn mà không cần viết JQL | S | | | |
| JSEARCH-P04 | **Lấy hết kết quả** bằng phân trang qua API (bỏ giới hạn 500) | Tìm theo dự án lớn | M | | | |
| JSEARCH-P05 | **Sửa nhanh hạn** trong bảng, ghi lên Jira bằng luồng xác nhận chung | Đổi hạn ngay sau khi tìm | M | | | |

### Đề xuất thêm của bạn

-

---

## 11. Quản lý công việc (JTODAY)

> Dashboard "Hôm nay làm gì" từ ngày 25/12/2026, là trang mở đầu tiên của tài khoản Jira. Bảng Kanban theo ngày trước đây (JBOARD-01 đến JBOARD-08) đã gỡ: kéo đổi hạn, tải mỗi ngày và ghi hạn lên Jira nay ở màn Lập lịch (mục 12d); xem theo tháng không còn, theo quyết định của chủ dự án.

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| JTODAY-01 | **Chỉ đọc Jira khi bấm Đồng bộ**; dữ liệu giữ trong trình duyệt, có ghi giờ đồng bộ. Quá hạn và hôm nay luôn tính theo ngày đang xem | | |
| JTODAY-02 | Bốn ô số: Đã log hôm nay so với giờ một ngày, Quá hạn, Hạn hôm nay, Chờ tiếp nhận | | |
| JTODAY-03 | **Việc hôm nay**: Đang làm, Quá hạn chưa bắt đầu, Hạn hôm nay, Chờ người khác; mỗi việc hiện một lần, có nút Log giờ và đổi trạng thái, bấm dòng mở chi tiết | | |
| JTODAY-04 | **Cần xử lý**: ngày thiếu giờ, việc xong chưa log, bị mở lại, chưa ước tính, chưa có hạn, bình luận mới…; mục bằng 0 thì ẩn, bấm vào mở đúng chỗ xử lý | | |
| JTODAY-05 | **Tuần này**: giờ đã log và còn phải làm từng ngày; bấm sang Lập lịch | | |
| JTODAY-06 | **Issue cha đang mở** còn việc của bạn, kèm giờ còn lại và hạn | | |
| JTODAY-07 | Log giờ hoặc đổi trạng thái ở đây thì dòng đó cập nhật ngay; màn khác vừa ghi thì nhắc bấm Đồng bộ | | |

### Đã biết / chưa kiểm tra

- Mới kiểm bằng dữ liệu Jira giả; chưa thử với Jira thật.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| JBOARD-P04 | Hiện **ngày lễ / nghỉ phép** chung cho mọi màn hình (xem APP-P06); Lập lịch đã có ngày nghỉ riêng | Không xếp việc vào ngày nghỉ | S | | | |
| JBOARD-P05 | **Xem việc của người khác** trong nhóm (nếu tài khoản Jira có quyền) | Trưởng nhóm theo dõi tải từng người | L | | | |

### Đề xuất thêm của bạn

-

---

## 12. Công việc Jira – Sắp xếp tự động (JAUTO)

> **Đã gỡ ngày 23/12/2026**, thay bằng màn Lập lịch (mục 12d). Ngày nghỉ (JAUTO-P01), khóa ngày (một phần JAUTO-P02) và xếp theo độ ưu tiên (JAUTO-P03) đã có ở màn mới. Bảng dưới giữ lại để tra cứu.

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| JAUTO-01 | Luồng 3 bước: Chọn subtask → Xếp lịch → Lịch đề xuất | | |
| JAUTO-02 | Bước 1: bộ lọc (dự án, trạng thái, mã/tên, khoảng hạn), bảng có Ước tính / Đã log / Còn lại; cảnh báo subtask chưa ước tính (link mở Jira); nhớ bộ lọc | | |
| JAUTO-03 | Bước 2: ngày bắt đầu, số giờ mỗi ngày, bỏ cuối tuần, tính cả giờ của việc đã có hạn, "Xếp trước" một số subtask, thứ tự tiêu chí; nhớ lựa chọn | | |
| JAUTO-04 | Bước 3: xem dạng Bảng (nhóm theo ngày, "6h / 8h") hoặc Lịch (kéo thẻ sang ngày khác); "Hạn cũ → Hạn mới" | | |
| JAUTO-05 | Bỏ đề xuất / **Ghi lên Jira** (dùng chung hộp xác nhận và báo kết quả với tab Quản lý) | | |

### Đã biết / chưa kiểm tra

- Mới kiểm tra với dữ liệu giả (dữ liệu giả không lọc theo mã/tên subtask).

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| JAUTO-P01 | Bỏ qua **ngày lễ / nghỉ phép** khi xếp (xem APP-P06) | Lịch đề xuất khả thi hơn | M | | | |
| JAUTO-P02 | **Khóa ngày** (không xếp vào ngày đã kín họp) hoặc đặt số giờ riêng cho từng ngày | Sát lịch thật | M | | | |
| JAUTO-P03 | Xếp theo **độ ưu tiên Jira** | Việc gấp lên trước mà không phải chọn tay | S | | | |
| JAUTO-P04 | **Lưu nhiều cấu hình** (ví dụ "Tuần thường", "Tuần release") | Đổi kiểu xếp nhanh | S | | | |

### Đề xuất thêm của bạn

-

---

## 12b. Quy trình (JWF)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| JWF-01 | Màn **Quy trình** (`/workflow.html`): mỗi workflow trong danh mục Workflow là một tab (thêm "Tất cả", và "Khác" cho loại issue không workflow nào phủ), dải tab trắng như Tệp & thư mục: icon, tên ngắn (bỏ đuôi phiên bản), "số trạng thái · số việc", ghim một tab để mở sẵn | | |
| JWF-02 | **Chỉ tải tab đang mở**: JQL `assignee = currentUser() AND issuetype in (loại của workflow) AND status in (trạng thái đang chọn)`, không lọc dự án; việc mà danh mục xếp vào workflow khác bị bỏ ở trình duyệt. Các tab khác chỉ đếm (`maxResults=0`). Đã tải thì giữ đến khi Làm mới, đồng bộ hoặc đổi lọc trạng thái. Tìm bằng POST với `validateQuery` boolean (Jira Server/Data Center), lỗi hiện kèm lời Jira | | |
| JWF-03 | Lọc trạng thái (Kendo MultiSelect) theo từng tab: mặc định mọi trạng thái trừ đã xong, có "Chọn tất cả" / "Trừ đã xong", nhớ trong trình duyệt; không còn ô phạm vi (dự án / bộ lọc / JQL) | | |
| JWF-04 | Tìm theo mã, tiêu đề, người xử lý; chip Quá hạn / Đang chờ / Chưa ước tính và theo từng trạng thái (đếm sẵn) | | |
| JWF-05 | Danh sách dính liền chi tiết trong một khối trắng (theo mockup), mỗi cột cuộn riêng (điện thoại: danh sách rồi chi tiết, có nút quay lại). Dòng: mã, trạng thái, giờ cập nhật; tiêu đề; loại · workflow, ưu tiên, ước tính, chữ cái đầu người xử lý. Chi tiết: Jira › dự án › mã, Mở trên Jira, khối "Chuyển trạng thái hợp lệ" (Kendo ComboBox), thông tin chính, các tab ở JWF-22 | | |
| JWF-06 | Chuyển trạng thái (ghi lên Jira, luôn hỏi xác nhận): một danh sách các trạng thái đi tới được (pill, theo thứ tự workflow, mỗi trạng thái một dòng), không tách bước trực tiếp với nhiều bước; trạng thái cần nhiều bước (đường ngắn nhất trong danh mục, tối đa 4 bước) được cảnh báo trong hộp xác nhận, liệt kê các trạng thái đi qua và hỏi "Tiếp tục (n bước)"; issue của workflow chưa biết thì lấy bước Jira đang cho | | |
| JWF-07 | Hộp thoại xác nhận: danh sách issue cũ → mới, các trạng thái sẽ đi qua; hỏi Jira trước (issue còn ở trạng thái đó không, bước có được cho không, có cần Resolution không); chọn Kết quả xử lý khi bước đòi; kết quả từng issue, dừng ở bước lỗi kèm lời Jira; mỗi issue một dòng lịch sử hoạt động | | |
| JWF-08 | Menu chuột phải (hoặc Shift+F10) trên dòng: các trạng thái đi tới được (một danh sách), mở Jira, chép mã | | |
| JWF-09 | Chọn nhiều việc cùng trạng thái và cùng workflow (ô chọn trên dòng), thanh chuyển hàng loạt | | |
| JWF-10 | Chế độ **Kanban** (nút Danh sách / Kanban, nhớ trong trình duyệt; chỉ ở tab workflow): mỗi trạng thái một cột theo thứ tự workflow, xem 3 cột một lần (điện thoại 1 cột) với nút ‹ ›, đầu cột có số việc | | |
| JWF-11 | Ghim một cột: mở tab hoặc tải lại thì cột ghim nằm giữa | | |
| JWF-12 | Kéo thẻ sang cột khác: cột đi tới được thì sáng, cột không có đường thì mờ và từ chối (báo lý do); thả hợp lệ thì vẫn hỏi xác nhận như JWF-07. Tick nhiều thẻ cùng cột để chuyển cả nhóm; Shift+F10 trên thẻ mở menu các bước | | |
| JWF-13 | Ngăn chi tiết trượt phải trên Kanban (thông tin, các tab ở JWF-22, ô chuyển trạng thái); Thu vào giữ thẻ đang chọn và để nút mở lại ở mép phải, Đóng hoặc Esc bỏ chọn | | |
| JWF-14 | Không tự tải lại theo giờ: tab đang mở chỉ đọc lại khi bấm Làm mới hoặc khi đồng bộ workflow (ở màn này, ở màn Danh mục hay một cửa sổ khác của cùng trình duyệt); giữ tab, chế độ xem và việc đang chọn, các tab khác chỉ đếm lại; dòng đếm ghi giờ tải | | |
| JWF-15 | Phím tắt: J/K việc sau/trước, T menu chuyển, X chọn việc, [ ] cột Kanban, Shift+L / Shift+K đổi chế độ; lệnh trong Ctrl+K: mở tab workflow, Danh sách, Kanban, làm mới, đồng bộ, xuất Excel | | |
| JWF-16 | Xuất Excel đúng những việc đang thấy (tab, tìm kiếm, chip): mã, tiêu đề, trạng thái, workflow, loại, ưu tiên, người xử lý, người yêu cầu, hạn, số ngày trễ, ước tính, dự án, cập nhật | | |
| JWF-17 | Ngưỡng số việc cho từng cột Kanban (nhớ trong trình duyệt theo workflow): vượt thì đầu cột tô cảnh báo "5 / 4"; hộp xác nhận báo trước khi một lần chuyển làm cột vượt ngưỡng | | |
| JWF-18 | Dự án mà tài khoản không quản trị (không có trong danh mục): workflow được suy ra từ scheme dùng chung theo loại issue, nếu trạng thái của việc thuộc workflow đó; tab Workflow ghi "suy ra từ scheme dùng chung". Việc vẫn không xác định được chỉ hiện ở Danh sách. Bảng Kanban lọc theo chip và ô tìm như danh sách | | |
| JWF-19 | **Log giờ** cho subtask (chi tiết, menu chuột phải, thanh chọn nhiều, phím L, Ctrl+K) bằng hộp của màn Yêu cầu; chuyển subtask sang `Done` thì hỏi log trước. Issue không phải subtask thì không log | | |
| JWF-20 | Chuyển subtask sang `Done` thì chọn được trạng thái mới cho **issue cha** ngay trong hộp (log và chuyển trạng thái), mặc định giữ nguyên; chỉ chuyển khi mọi subtask trong hộp đã xong. Dùng chung cho Quy trình, Yêu cầu, Lập lịch | | |
| JWF-21 | Mọi **mã issue** ở Quy trình, Yêu cầu, Lập lịch và các hộp của chúng là liên kết mở issue trên Jira (tab mới); bấm mã không chọn dòng hay thẻ | | |
| JWF-22 | **Chi tiết issue dùng chung** cho Quy trình, Yêu cầu, Lập lịch: subtask có tab **Subtask**, **Issue cha**, rồi **Workflow** ở cuối; issue không có cha chỉ có tab **Issue** và Workflow. Mỗi tab nội dung gồm mô tả, tệp đính kèm, subtask cùng cha (tab Issue cha) và **bình luận ở dưới cùng**, không tách tab riêng | | |
| JWF-23 | **Xem tệp đính kèm ngay trong Toolkit**, không phải tải về và không cần đăng nhập Jira trên trình duyệt: ảnh (phóng to, thu nhỏ, kéo), PDF, video, âm thanh, Excel (từng trang tính, chỉ dữ liệu), Word (.docx), CSV, JSON, Markdown, văn bản và mã nguồn. ← → chuyển tệp, mở tab mới, tải xuống. Loại khác (doc, rtf, zip) và tệp quá lớn thì có nút tải xuống. Mọi tệp của issue đều được liệt kê, kể cả tệp không nhắc trong mô tả | | |
| JWF-24 | **Viết bình luận và đính kèm tệp** vào subtask hoặc issue cha: dán ảnh bằng Ctrl+V vào đúng chỗ trong bình luận, kéo thả, chọn tệp (tối đa 25 MB mỗi tệp). Luôn hỏi xác nhận trước khi ghi lên Jira; mất trả lời thì đọc lại Jira, không tự gửi lại. Bản nháp giữ khi đổi tab hoặc đổi việc. Không có quyền thì ẩn ô viết | | |
| JWF-25 | Bình luận của người khác có sau lần xem gần nhất gắn nhãn **Mới**, tab có chấm khi còn bình luận mới chưa xem. Nhớ trên từng trình duyệt | | |

### Đã biết / chưa kiểm tra

- Mới thử với dữ liệu Jira giả (bản Server và Web). Chưa thử Jira thật: độ dài JQL khi scheme có hàng trăm dự án, đã đọc thử tệp đính kèm trên Jira thật (25/12/2026).
- **Viết bình luận và đính kèm tệp chưa ghi thử trên Jira thật**, mới kiểm bằng dữ liệu giả.
- Chuyển trạng thái đã ghi thật trên 2 issue test (22/12/2026): một bước, và hai bước liền. Bước có Resolution hoặc validator trên Jira thật chưa kiểm tra (bước đòi trường khác Resolution thì báo và mở Jira).
- Kanban và tiện ích (phím tắt, tự làm mới, xuất Excel) làm ở các giai đoạn sau.

---

## 12c. Yêu cầu (JREQ)

Kế hoạch và các quyết định: `docs/REQUESTS_SCREEN_PLAN.md`. Đã xong giai đoạn A (xem), B (chuyển trạng thái), C (tạo subtask) và D (log giờ). Mọi lần ghi lên Jira đều hỏi xác nhận.

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| JREQ-01 | Màn **Yêu cầu** (`/requests.html`) lấy subtask của tôi làm đơn vị, 8 tab: Tất cả, Chờ tiếp nhận, Đã tiếp nhận, Đang xử lý, Đã hoàn tất, Chưa hoàn tất (vàng), Đã mở lại (đỏ), Ngày hôm nay. Số đếm là tổng của tab, không đổi theo ô lọc | | |
| JREQ-02 | Dòng tạm (nền sọc) cho issue cha giao cho tôi mà tôi chưa có subtask: "(chưa có subtask)", hoặc "(bạn chưa có subtask)" khi người khác đã có | | |
| JREQ-03 | "Chưa hoàn tất": subtask đã xong nhưng issue cha chưa tới `Ready To Test`, theo workflow của cha. Cha không có bước này (Epic, Task, Build Release) thì tính là đã hoàn tất | | |
| JREQ-04 | "Đã mở lại": issue cha bị kéo về trước `Ready To Test` sau khi subtask xong; hết cảnh báo khi tôi có subtask mới cùng cha | | |
| JREQ-05 | Lọc theo mã, tiêu đề, issue cha; chip Quá hạn, Chưa có hạn, Chưa ước tính, Bị từ chối (tab Tất cả); sắp xếp theo hạn, ưu tiên, cập nhật; việc đã xong trong 30 / 60 / 90 ngày (khi bỏ chọn "Ẩn việc đã xong", JREQ-26) | | |
| JREQ-06 | Chi tiết: đường dẫn dự án › cha › subtask, chép mã, mở trên Jira, cảnh báo, thông tin, các tab Subtask, Issue cha (gồm subtask cùng cha: của tôi, người khác chỉ đếm), Lịch sử (chuyển trạng thái và log theo thời gian), Workflow; tệp đính kèm và bình luận như JWF-22 đến JWF-25 | | |
| JREQ-07 | "Hôm nay đã log x / 8h", giờ tải gần nhất, Làm mới. Không tự tải lại theo giờ | | |
| JREQ-08 | Phím: `/` hoặc Ctrl+P tìm, J/K việc sau/trước, T menu chuyển trạng thái, L log giờ, N tiếp nhận hoặc thêm subtask, X chọn hoặc bỏ chọn; lệnh mở từng tab, tạo subtask, log giờ và làm mới trong Ctrl+K | | |
| JREQ-09 | Chuyển trạng thái một subtask từ chi tiết, menu chuột phải (hoặc Shift+F10) hay phím T, cùng hộp xác nhận với màn Quy trình (JWF-07). Chuyển xong thì dòng tự sang đúng tab. Chọn `Done` thì mở hộp log giờ trước (JREQ-15) | | |
| JREQ-10 | Chọn nhiều subtask (tối đa 50), kể cả khác trạng thái: mỗi việc đi đường riêng, việc không tới được thì giữ nguyên và ghi lý do. "Chọn các dòng đang hiện", Shift + bấm chọn một dải; ghi rõ số việc đã chọn mà đang không hiện. Một việc lỗi không chặn việc khác và vẫn được chọn để thử lại | | |
| JREQ-11 | Đẩy issue cha sang `Ready To Test` ngay trong cảnh báo "Chưa hoàn tất": ghi "3/5 subtask đã xong", chỉ là nút chính khi mọi subtask của cha đã xong; cảnh báo riêng khi còn subtask chưa xong, khi đi qua `Review Code`, khi cha không giao cho tôi | | |
| JREQ-12 | Tạo subtask trên Jira: **Tiếp nhận** (việc chờ tiếp nhận), **Tạo subtask xử lý lại** (việc bị mở lại; tiêu đề có `[Xử lý lại]`, loại `Fixing bug`), **Thêm subtask cùng cha**; từ cảnh báo, tab Subtask cùng cha, menu chuột phải hoặc phím N. Điền sẵn tiêu đề, Sub-task Type, hạn, ưu tiên theo cha, giao cho tôi; ước tính `4h`, `1d 2h`, `1,5h`; chép mô tả của cha. Cảnh báo khi trùng tiêu đề, hạn đã qua hoặc muộn hơn cha, cha đã đóng | | |
| JREQ-13 | Mỗi dòng tiêu đề tạo một subtask (tối đa 10). Trạng thái ban đầu mặc định `To Do`; chọn `In Progress` thì tạo xong tự chuyển, chuyển lỗi thì giữ subtask và cho thử lại riêng bước này. Tùy chọn chuyển luôn issue cha sang `In Developing`, mặc định bật khi tiếp nhận và xử lý lại | | |
| JREQ-14 | Không tạo trùng khi mất mạng hoặc bấm hai lần: kết quả chưa rõ thì phải bấm "Kiểm tra lại trên Jira", Jira chưa có mới được tạo lại | | |
| JREQ-15 | **Log giờ** cho một hoặc nhiều subtask (tối đa 20) từ chi tiết, thanh chọn nhiều, menu chuột phải hoặc phím L: ngày, thời gian làm (`1h 30m`, `1,5h`), giờ bắt đầu tự nối tiếp (bỏ giờ nghỉ trưa và log đã có, sửa được), nội dung, ước tính còn lại (tự giảm, giữ nguyên, về 0). Bấm nhanh `30m`, `1h`, `2h`, `4h`, `8h`, kèm giờ gợi ý (phần còn thiếu của ngày, ước tính còn lại, giờ đã làm) chỉ ghi số giờ, trỏ vào mới nói lý do | | |
| JREQ-15A | Hộp **Log giờ** (mọi màn Jira) **điền sẵn thời gian** theo ước tính, hoặc phần còn lại nếu đã log một phần, và **điền sẵn nội dung** bằng tiêu đề subtask; sửa được trước khi ghi | | |
| JREQ-15B | Hộp log và hộp chuyển trạng thái **chia cụm theo issue cha**: đầu cụm là issue kèm ô chọn trạng thái của nó, bên dưới là từng subtask kèm ô trạng thái riêng; chọn nhiều subtask thì có thêm ô "Chuyển tất cả subtask sang". Issue chỉ chuyển khi các subtask trong cụm đã ghi xong | | |
| JREQ-15C | **Bắt đầu lúc**: chọn trong danh sách mỗi 30 phút (giờ đã có log thì mờ và ghi mã việc) hoặc gõ giờ bất kỳ, cả giờ lẻ: `16`, `930`, `16:15` | | |
| JREQ-15D | **Ngày log mặc định là hạn của subtask** (hạn chưa tới, hoặc lùi quá giới hạn WorklogPRO thì là hôm nay). Log ngày khác hạn thì hạn subtask đổi theo, mỗi dòng có ô đánh dấu riêng; việc còn làm tiếp và hạn muộn hơn hôm nay thì không đánh dấu sẵn | | |
| JREQ-15E | **Đồng bộ issue cha**: đánh dấu thì issue cha hiện ô chọn trạng thái và đổi hạn theo ngày log; không đánh dấu thì chỉ hiện tên, không đổi gì. Đánh dấu sẵn khi issue thuộc loại đã chọn ở màn Danh mục và đang giao cho mình. Còn subtask khác tới hạn muộn hơn thì lấy ngày đó | | |
| JREQ-16 | Ô **Làm thêm giờ (OT)** ghi vào "Over Time?" của WorklogPRO, đọc lại sau khi ghi và báo nếu Jira lưu khác. Jira không có WorklogPRO thì ẩn ô này | | |
| JREQ-17 | Log xong tự chuyển trạng thái (tùy chọn): log trước, chuyển sau; log lỗi thì giữ nguyên trạng thái, việc khác vẫn tiếp tục. "Chỉ chuyển trạng thái, không log" khi không cần log | | |
| JREQ-18 | Cảnh báo, không chặn: quá giờ trong ngày mà không đánh dấu OT, ngày nghỉ, trùng khung giờ (ghi rõ trùng với log nào, từ mấy giờ đến mấy giờ, kèm nút đổi sang giờ trống kế tiếp), giờ chưa tới, vượt ước tính. Không ghi trùng khi mất mạng hoặc bấm hai lần, như JREQ-14 | | |
| JREQ-19 | **Chặn** log cho ngày lùi quá giới hạn của WorklogPRO (đang là 1 ngày): báo ngay dưới ô Ngày, ghi rõ ngày sớm nhất được log; vai trò được miễn thì không chặn | | |
| JREQ-20 | Chia giờ còn thiếu của ngày cho các dòng trống theo ước tính, từng 15 phút; xem và sửa trước khi ghi | | |
| JREQ-21 | Gợi ý giờ đã làm theo thời gian subtask ở trạng thái đang xử lý, chỉ tính giờ làm và trừ giờ đã log; bấm mới điền | | |
| JREQ-22 | Thêm hoặc bỏ subtask ngay trong hộp log; mỗi dòng chọn trạng thái riêng hoặc giữ nguyên | | |
| JREQ-23 | Sau khi log: ước tính còn lại bằng 0 thì hỏi chuyển `Done`; mọi subtask của cha đã xong thì gợi ý chuyển issue cha | | |
| JREQ-24 | Xóa log vừa ghi ngay trong hộp kết quả (hỏi lại một lần): chỉ log của mình, trả ước tính còn lại về như cũ, không đổi trạng thái | | |
| JREQ-25 | **Tiếp nhận nhiều**: đánh dấu các dòng chờ tiếp nhận (tối đa 20) rồi bấm "Tiếp nhận N issue" (hoặc phím N, menu chuột phải). Mỗi issue cha một dòng: tiêu đề của cha, Sub-task Type `Developing`, `To Do`, `2h`, hạn hôm nay, sửa được; ưu tiên theo cha, giao cho tôi. Tạo xong issue cha tự chuyển sang `In Developing`, chỉ ghi chú. Dòng lỗi không chặn dòng khác, làm tiếp được phần còn lại, không tạo trùng (JREQ-14) | | |
| JREQ-26 | Ô **Ẩn việc đã xong**, mặc định bật, được nhớ: ẩn tab "Đã hoàn tất", việc đã xong và bị từ chối. Bỏ chọn thì hiện lại, kèm ô chọn số ngày. "Chưa hoàn tất" và "Đã mở lại" luôn hiện | | |
| JREQ-27 | Tab **Cần bổ sung**: issue của bạn đã xong (hoặc đã qua "Ready To Test") mà bạn chưa có subtask, và subtask đã xong (hoặc issue cha đã xong) mà chưa log giờ. Theo số ngày đang chọn, không bị "Ẩn việc đã xong" che; chip Thiếu subtask, Chưa log giờ; nút Tạo subtask, Log giờ | | |
| JREQ-28 | Hộp log: **mỗi subtask một ngày**, tổng và chia giờ theo từng ngày; ngày quá giới hạn của WorklogPRO báo ngay ở dòng, có nút đổi sang ngày sớm nhất được log; điền tiêu đề cho mọi dòng trống | | |
| JREQ-29 | Mỗi dòng hiện **số bình luận và số tệp** của subtask cộng issue cha (rê chuột để xem từng phần) và nhãn **Mới** khi có bình luận chưa xem. Đọc sau khi danh sách đã hiện | | |

### Đã biết / chưa kiểm tra

- Số đếm từng tab đã đối chiếu với Jira thật (22/12/2026). "Đã mở lại" chưa có trường hợp thật, mới kiểm bằng dữ liệu giả.
- Chuyển trạng thái và đẩy issue cha đã ghi thật trên 1 subtask và 1 Story test (22/12/2026). Chuyển nhiều việc một lần mới kiểm bằng dữ liệu giả.
- Tạo subtask, log có OT và xóa log chưa được xác nhận trên Jira thật; các bước tự thử ở mục 9 của kế hoạch.
- Subtask đã `Done` không chuyển ngược được trên Jira thật.

---

## 12d. Lập lịch (JSCH)

Quyết định, quy tắc và cách thử trên Jira thật: `docs/SCHEDULE_SCREEN_PLAN.md`. Mọi thay đổi là bản nháp cho tới khi xác nhận ghi lên Jira.

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| JSCH-01 | Bảng tuần: mỗi ngày làm việc một cột, thanh tải kèm chữ "Còn 3h", "Đủ giờ", "Quá 1h"; hôm nay ghi số giờ làm việc còn lại, ngày đã qua ghi giờ **đã log thật** trên Jira ("Đã log 8h"), "Chờ log 5h", "Trễ 4h". Việc trễ của tuần đang xem nằm đúng ngày đã xếp. Tổng giờ tuần so với quỹ giờ, dải tải 5 tuần tới | | |
| JSCH-02 | Cột "Chưa phân bổ": Quá hạn (của tuần khác), Chưa có hạn, Issue chưa có subtask; tìm theo mã, tiêu đề, issue cha | | |
| JSCH-03 | Kéo thả giữa các ngày và về cột trái. Ngày nghỉ, việc đã xong và việc đang khóa không nhận; ngày đã qua chỉ nhận khi còn thiếu giờ và còn log được (hoặc là hạn cũ của chính việc đó). Luôn nói lý do | | |
| JSCH-04 | Kéo issue chưa có subtask vào ngày: thẻ nét đứt "Sẽ tạo subtask" với ước tính mặc định; subtask chỉ được tạo khi ghi lên Jira | | |
| JSCH-05 | Menu chuột phải (Shift+F10, nút "…"): chuyển trạng thái, log giờ, khóa ngày, sửa ngày và ước tính, chuyển sang ngày khác kèm giờ của ngày đó, đưa về chưa phân bổ | | |
| JSCH-06 | Bấm thẻ mở chi tiết bên phải: tab Subtask, Issue cha, Workflow với mô tả, tệp đính kèm và bình luận (JWF-22 đến JWF-25) | | |
| JSCH-07 | **Xếp tự động** theo 4 nhóm ưu tiên (bật tắt, đổi thứ tự), từ ngày, số tuần, giờ mỗi ngày, quỹ tuần; nhập nhanh ước tính còn thiếu và chọn issue muốn tiếp nhận. Cho biết trước sẽ xếp được bao nhiêu việc; việc không có chỗ được liệt kê kèm lý do | | |
| JSCH-07A | Xếp tự động: tùy chọn **Không lấy việc của các tuần trước** (được nhớ): việc chưa xong có ngày trước tuần bắt đầu xếp giữ nguyên ngày, không được hỏi ước tính và được đếm ở phần xem trước. Ngăn rộng hai cột từ 900px, tiêu đề dài xuống dòng, mã subtask và issue mở Jira | | |
| JSCH-08 | **Dồn lịch**: đẩy lịch về sau, hoặc chỉ dời phần dư; có thể kèm việc quá hạn. Hết chỗ thì sang tuần sau | | |
| JSCH-09 | Bản nháp: số thay đổi, hoàn tác từng bước, bỏ hết, hỏi lại khi rời trang | | |
| JSCH-10 | **Ghi lên Jira**: liệt kê subtask sẽ tạo, hạn cũ → mới, ước tính, hạn issue cha (chọn từng issue); báo kết quả từng dòng, không ghi đè hạn vừa bị người khác đổi, dòng lỗi giữ trong nháp | | |
| JSCH-11 | Cài đặt: ca sáng, ca chiều, ngày làm việc, ngày nghỉ, quỹ giờ tuần, số tuần, ngưỡng issue tạo lâu, ước tính mặc định. Lưu trên trình duyệt | | |
| JSCH-12 | Phím: J/K thẻ sau/trước, Shift+←/→ dời ngày, `[` `]` đổi tuần, T menu, E sửa ngày, L log giờ, P khóa, Ctrl+Z hoàn tác, `/` tìm; các lệnh trong Ctrl+K | | |
| JSCH-13 | Điện thoại: xem từng ngày, chuyển ngày bằng menu | | |
| JSCH-14 | **Chọn nhiều thẻ** ở nhiều ngày (ô chọn, Ctrl+bấm, phím X, nút chọn cả ngày; đang chọn thì bấm thẻ là chọn thêm, Esc bỏ chọn) rồi log hoặc chuyển trạng thái một lần; mỗi log vào đúng ngày của thẻ, ngày chưa tới thì vào hôm nay | | |
| JSCH-15 | **Nhận ra trạng thái ngay trên thẻ**: việc trễ nền đỏ nhạt và nhãn "Trễ N ngày", việc khóa có nhãn "Đã khóa", việc xong thu còn một dòng dưới "Đã xong N"; trạng thái "To Do" không ghi | | |
| JSCH-16 | **Khóa nhanh**: nút hai ô **Mở \| Khóa** trên từng thẻ, từng ngày, các thẻ đang chọn và trong chi tiết; khóa một phần thì ghi "Đã khóa 2/5 việc"; "Hủy tất cả khóa" cho mọi tuần (có hỏi lại) | | |
| JSCH-17 | **Bổ sung giờ cho ngày đã qua**: kéo việc vào, hoặc nút "Bổ sung giờ" liệt kê việc còn log được, đánh dấu việc vừa số giờ thiếu (không tự chọn). Việc xếp vào có nhãn "Chờ log"; nút "Log … việc" mở hộp Log giờ với đúng ngày, log xong thì hạn đổi theo. "Ghi lên Jira" không ghi các việc này | | |
| JSCH-18 | Xếp tự động và Dồn lịch **giữ nguyên việc chờ log và việc đã log đủ** ở ngày đã qua; bỏ chọn "Giữ ngày của … việc chờ log" để xếp lại như việc quá hạn | | |
| JSCH-19 | **Nhắc hạn log** phía trên bảng: ngày đã qua còn thiếu giờ ("Hôm nay là ngày cuối còn log được"), và hôm nay khi tới ngày làm việc kế tiếp thì không log lùi được nữa | | |

### Đã biết / chưa kiểm tra

- Số việc mở, quá hạn, chưa có hạn và chưa ước tính đã đối chiếu với Jira thật (23/12/2026). Mọi lệnh ghi mới kiểm bằng dữ liệu giả; các bước tự thử ở mục 6 của kế hoạch.
- Chưa thử bản Desktop.

---

## 12e. Cây dự án (JTREE)

Quyết định, quy tắc dựng cây và cách thử trên Jira thật: `docs/PROJECT_TREE_PLAN.md`.

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| JTREE-01 | Chọn dự án bằng ô gõ mã hoặc tên, một danh sách chung; xóa trống rồi rời ô thì hiện lại dự án đang mở; tải lại, mở hết, thu gọn, ẩn việc đã xong | | |
| JTREE-02 | Cây Dự án → Epic (lồng nhau được) → Issue → Subtask dựng từ Epic Link, liên kết "is parent of" và subtask. Epic và issue hiện trước, subtask nạp ở nền; mở hết hơn 12.000 dòng vẫn mượt | | |
| JTREE-03 | Lọc theo mã hoặc tiêu đề, không phân biệt dấu, giữ đường dẫn tới chỗ khớp và tô chữ khớp | | |
| JTREE-04 | Ghim một nhánh mở mặc định cho mỗi dự án (trên dòng, ở chi tiết, phím P). Lưu trong trình duyệt | | |
| JTREE-05 | Chi tiết nhánh: đường dẫn, lên nhánh cha, thông tin, nhân sự, giờ ước tính / đã log / còn lại (issue gồm subtask, Epic cộng các issue ngay bên trong), mô tả, tệp đính kèm, bảng nhánh con, liên kết công việc, bình luận ở cuối (JWF-23 đến JWF-25) | | |
| JTREE-06 | Bấm mã mở nhánh đó trên cây, kể cả mã của dự án khác; nút Back và liên kết gửi cho người khác dùng được; icon cạnh mã mở Jira | | |
| JTREE-07 | Tạo issue ở gốc dự án hoặc trong Epic, dự án và nhánh cha khóa cố định; tạo subtask trong issue hoặc ngay trong Epic. Nút không dùng được thì khóa và nói lý do; không tạo trùng khi mất kết nối | | |
| JTREE-08 | Chuyển trạng thái (chi tiết, chuột phải, phím T), log giờ cho subtask (phím L), dùng chung hộp thoại với các màn Jira khác | | |
| JTREE-09 | Kéo thanh giữa để đổi độ rộng (chuột, ← →, bấm đúp về mặc định); điện thoại xếp dọc | | |
| JTREE-10 | Menu chuột phải ở Yêu cầu, Lập lịch, Quy trình có "Xem trên cây dự án" | | |

### Đã biết / chưa kiểm tra

- Số mục trên cây khớp Jira thật ở 4 dự án (24/12/2026). Tạo issue mới kiểm bằng dữ liệu giả; các bước tự thử ở mục 6 của kế hoạch.
- Thứ tự theo Rank của Jira, có thể khác thứ tự kéo tay trong BigPicture.
- Bản Web đã kiểm bằng dữ liệu giả; chưa thử bản Desktop.

---

## 12a. Danh mục Jira (JCAT)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| JCAT-01 | 11 danh mục: Dự án (tất cả dự án tài khoản xem được), Trạng thái + nhóm trạng thái, Loại issue, Sub-task Type, Độ ưu tiên, Kết quả xử lý, Bộ lọc yêu thích, Người dùng, Version (chỉ các dự án chọn trong Thiết lập, tối đa 50), Workflow, Cấu hình Jira (giờ/ngày, phiên bản, mã trường Sub-task Type) | | |
| JCAT-02 | Chỉ đồng bộ khi bấm "Đồng bộ" (từng dòng hoặc tất cả). Lần đầu, khi chưa có danh mục nào, Toolkit tự lấy một lần (trừ Version), mỗi phiên trình duyệt thử một lần; không đồng bộ khi đăng nhập hay tải lại trang | | |
| JCAT-03 | Nơi lưu: site IIS và máy tính lưu trong cơ sở dữ liệu theo tài khoản và địa chỉ Jira (bảng `JiraCatalogs`); bản Web lưu trên trình duyệt (localStorage, khoảng 100–250 KB với dữ liệu thật), trạng thái chờ và giờ/ngày trong cookie | | |
| JCAT-04 | Hai tab. **Danh mục**: bảng một dòng mỗi danh mục, chia ba nhóm (Dữ liệu Jira, Thuộc tính issue, Hệ thống), có số mục, lần đồng bộ ("18 ngày trước", rê chuột thấy ngày giờ), nút Xem và Đồng bộ luôn hiện; dòng tóm tắt báo lần đồng bộ cũ nhất; chưa chọn dự án lấy Version thì dòng Version có liên kết sang Thiết lập. Xem từng danh mục trong hộp thoại có ô tìm. **Thiết lập**: thanh Hủy / Lưu chỉ hiện khi có thay đổi; thay đổi chưa lưu được giữ khi đồng bộ và được hỏi lại khi đóng màn hình | | |
| JCAT-05 | Thiết lập: danh sách **trạng thái chờ** (tính là đang làm, không tính trễ hạn; mặc định Pending, Waiting for support / customer / approval, Escalated, In Following Up, Work in progress) và dự án lấy Version; danh sách **loại issue cha tự đánh dấu "Đồng bộ issue cha"** khi log giờ (JREQ-15E; mặc định Story, Task, Bug, Bug after release, Enhancement, Improvement, New Feature, Support; bản Web lưu trên trình duyệt) | | |
| JCAT-06 | Các màn Jira dùng danh mục: ô Dự án / Trạng thái / Sub-task Type / Người thực hiện / Người báo cáo ở tab Tìm kiếm (Kendo ComboBox, vẫn gõ được giá trị khác), danh sách dự án ở Sắp xếp tự động, cột Sub-task Type, bảng "Giờ đã log theo loại công việc" ở Thống kê | | |
| JCAT-07 | Cách tính dùng chung (`JiraRules`): trạng thái lấy theo nhóm trạng thái của Jira (Cancelled, Rejected là xong), trạng thái chờ không trễ hạn, giờ tính từ giây, "1d" theo số giờ/ngày của Jira, ngày giờ đổi sang giờ Việt Nam | | |
| JCAT-08 | Danh mục **Workflow**: dò workflow scheme của mọi dự án qua API quản trị dự án của Jira (`/rest/projectconfig/1/workflowscheme/{key}`; chỉ đọc được dự án tài khoản quản trị, dự án Jira báo dùng chung scheme thì không hỏi lại), rồi đọc mỗi workflow một lần (`/rest/projectconfig/1/workflow`): scheme, loại issue → workflow (gán riêng hoặc theo mặc định), trạng thái theo thứ tự, bước chuyển (từ, tên, đến). Trang hiện tiến độ khi đang dò; không có trong lần tự đồng bộ đầu tiên | | |
| JCAT-09 | Tra cứu workflow dùng chung: máy chủ `IJiraCatalogService.GetWorkflowsAsync` → `JiraWorkflowLookup` (`WorkflowFor`, `StatusesOf`, `StepsFrom`), trình duyệt `ToolboxJiraCatalog.workflowFor / statusesOf / stepsFrom / projectOf`. Loại issue và trạng thái nhận id hoặc tên | | |
| JCAT-10 | Sơ đồ workflow trong hộp thoại Xem: tự sắp xếp từ trên xuống (Jira không cho đọc vị trí ô nếu không phải quản trị Jira), màu theo nhóm trạng thái, tên bước trên mũi tên; chuyển Sơ đồ / Bảng (nhớ trong trình duyệt); phóng to / thu nhỏ / về cỡ ban đầu, kéo để di chuyển; bấm một trạng thái (trên sơ đồ hoặc danh sách) để tô các bước đi được từ đó; lưu sơ đồ thành ảnh PNG | | |
| JCAT-11 | Ma trận Từ × Đến (cách xem mặc định khi mở hộp thoại Workflow, quyết định của chủ dự án 11/12/2026): hàng là trạng thái đi, cột là trạng thái đến, ô ghi tên bước; cột đầu đứng yên khi cuộn ngang; chọn một trạng thái thì tô hàng (bước đi ra) và các ô trong cột của nó (bước đi vào). Chuyển Ma trận / Sơ đồ / Bảng giữ trong lúc trang còn mở | | |
| JCAT-12 | Tab **Kết nối AI** (bản máy tính; trên IIS chỉ tài khoản trong `Ai:AllowedJiraUsers`, chỉ khóa API; `docs/AI_PLAN.md`): bật/tắt AI; thêm, sửa, xóa, kiểm tra, xếp thứ tự kết nối Claude, OpenAI hoặc máy chủ tương thích bằng khóa API; gửi thử có che dữ liệu nhạy cảm và xem trước; dự án không được gửi, giới hạn lượt mỗi ngày và cùng lúc; lượt, token và chi phí ước tính 30 ngày | | |
| JCAT-13 | Tab Kết nối AI, dùng ở các màn Jira: chọn kết nối riêng cho **gợi ý giờ** (tạo subtask, tiếp nhận nhiều issue), **tóm tắt issue** (chi tiết ở Yêu cầu, Quy trình), **soạn nội dung log** (hộp thoại log giờ); luôn xem trước nội dung đã che rồi mới gửi, chỉ điền khi bấm Dùng, có Hoàn lại. **Kiểm tra độ chính xác** trên 20 subtask đã xong; đạt thì mở gợi ý giờ cho nhiều issue cùng lúc | | |
| JCAT-14 | Tab Kết nối AI, **chương trình AI trên máy này** (chỉ Desktop): tìm Codex và Claude Code đã cài, xem phiên bản và tình trạng đăng nhập, chép lệnh đăng nhập, thêm làm kết nối không cần khóa API (tính vào gói của người dùng). Công cụ của chúng luôn bị tắt | | |
| JCAT-15 | Tab Kết nối AI, **đọc source khi gợi ý giờ** (mặc định tắt, chỉ Desktop): chọn thư mục, Toolkit tìm vài đoạn mã có vẻ liên quan và đưa vào bản xem trước; không đọc file cấu hình | | |
| JCAT-16 | Tab Kết nối AI, **cho ứng dụng AI hỏi Jira (MCP)** (mặc định tắt, chỉ Desktop): thêm Claude Desktop, Codex, Claude Code hoặc ứng dụng khác bằng cấu hình chép sẵn, chọn được hỏi những gì, xem lần dùng gần nhất, xóa để thu quyền. Chỉ đọc; che thông tin nhạy cảm, không có bước xem trước | | |
| JCAT-17 | Màn **Trợ lý Jira** (`/assistant.html`, nơi nào có AI): hỏi bằng tiếng Việt về việc trễ hạn, giờ đã log, nội dung issue, bước kế tiếp; AI trả lời từ dữ liệu Toolkit đọc trên Jira. Mặc định xem nội dung rồi mới gửi từng bước, có công tắc tự gửi. Chỉ đọc, không lưu cuộc hỏi | | |
| JCAT-18 | Màn **Điều phối AI** (`/ai-work.html`, chỉ Desktop; `docs/AI_WORK_PLAN.md`): chọn thư mục làm việc một lần, đọc hồ sơ issue mà AI đang xử lý; danh sách theo việc cần bạn trước hoặc bảng 7 chặng; chi tiết gồm quyết định, phạm vi, thay đổi trong git, kiểm chứng, hồ sơ; chép lệnh bước tiếp. Trả lời quyết định và ghi kết quả test tay thẳng vào hồ sơ khi bấm lưu, có bản lưu để khôi phục. Nối Claude Code để thấy AI đang đọc, sửa, chạy gì, và được báo khi AI hỏi, xong hoặc lỗi. Chạy từng bước của AI ngay từ Toolkit (hàng đợi, trả lời AI, duyệt viết code trong phạm vi, báo tệp đổi ngoài phạm vi); cần Claude Code từ 2.1.295. Chọn một trong hai quy trình cho mỗi issue, tự chạy bước sau, tạo bộ prompt còn thiếu cho thư mục, và so sánh số liệu hai quy trình | | |

### Đã biết / chưa kiểm tra

- Mới kiểm tra với dữ liệu giả (cả 3 bản: Server, Web, Desktop). Chưa thử với Jira thật: số lượng thật, việc đọc từng trang kết quả (trên 1.000 issue) và thời gian đồng bộ người dùng.
- Workflow: định dạng API lấy theo script `export_jira_workflow_catalog.py` của bạn và mới thử với dữ liệu giả; `/rest/projectconfig/1/...` là API nội bộ của Jira, có thể đổi khi nâng cấp. Dự án tài khoản không quản trị và không nằm trong danh sách dùng chung của scheme nào thì tra cứu trả "chưa biết". Danh mục không có id bước chuyển: muốn chuyển trạng thái thì lấy id lúc chạy qua `/rest/api/2/issue/{key}/transitions`.
- Danh mục Sub-task Type gom từ subtask của bạn trong một năm gần đây cộng với giá trị cho phép của trường; loại chưa ai dùng có thể thiếu.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| JCAT-P01 | Thống kê theo **khách hàng** (mỗi dự án là một khách hàng) | Biết giờ làm cho từng khách | M | | | |
| JCAT-P02 | Ô chọn **Version** khi tìm kiếm | Lọc theo đợt release | S | | | |

### Đề xuất thêm của bạn

-

---

## 13. So sánh nội dung (DIFF)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| DIFF-01 | Hai ô Bản gốc / Bản mới: Sao chép, Dán từ bộ nhớ tạm, Mở file hoặc kéo thả file (tối đa 5 MB, chỉ file văn bản), đếm ký tự và dòng, tên file hiện cạnh ô | | |
| DIFF-02 | So sánh (Ctrl/⌘+Enter) chạy ngay trên trình duyệt, không gửi nội dung lên máy chủ; xuống dòng Windows/Unix coi như nhau; tối đa 50.000 dòng mỗi bên | | |
| DIFF-03 | Xem Song song hoặc Hàng dòng (điện thoại luôn Hàng dòng); đếm +thêm / −xóa / ~sửa; tô chữ đổi trong dòng sửa | | |
| DIFF-04 | Tô màu code (highlight.js): tự nhận theo đuôi file hoặc nội dung, hoặc chọn trong ô Kendo ComboBox (gõ để lọc) SQL, C#, JavaScript, TypeScript, JSON, XML/HTML, CSS, YAML, PowerShell, Bash, Python, Java, Markdown, INI; tắt khi một bên dài hơn 5.000 dòng | | |
| DIFF-05 | Mặc định hiện mọi dòng; nút "Thu gọn dòng giống nhau" (tắt sẵn, nhớ lựa chọn) gập đoạn không đổi, giữ 3 dòng quanh mỗi thay đổi, bấm để hiện; "Đổi chỗ"; khung nhập tự thu gọn sau khi so sánh | | |
| DIFF-06 | Đi giữa các thay đổi bằng ↑ ↓ hoặc J / K, vị trí "2 / 6" | | |
| DIFF-07 | Sao chép nội dung từng bên (nút ở mỗi ô nhập và ở đầu mỗi cột kết quả); Xuất báo cáo (theo lựa chọn thu gọn): file HTML tự chứa, mở bằng mọi trình duyệt, in hoặc lưu PDF được | | |
| DIFF-08 | Gần đây: 10 lần so sánh gần nhất trên trình duyệt này (mỗi tài khoản một danh sách); bấm để nạp lại và so sánh; xóa từng mục hoặc xóa hết (có xác nhận) | | |

### Đã biết / chưa kiểm tra

- Lịch sử nằm trong trình duyệt, nên không đi theo tài khoản sang máy khác và không có trong file xuất dữ liệu Toolkit.
- Mỗi bên dài hơn khoảng 300.000 ký tự thì vẫn so sánh nhưng không lưu vào Gần đây.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| DIFF-P01 | Tùy chọn bỏ qua khoảng trắng, hoa/thường, dòng trống | Bớt nhiễu khi so sánh code đã định dạng lại | S | | | |
| DIFF-P02 | Định dạng JSON/XML trước khi so sánh | So sánh được file một dòng | S | | | |
| DIFF-P03 | So sánh hai thư mục hoặc file Excel | Mở rộng sang dữ liệu khác | L | | | |

### Đề xuất thêm của bạn

-

---

## 14. Thử code web (PLAY)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| PLAY-01 | Ô soạn 3 tab HTML / CSS / JS (CodeMirror 5): tô màu, số dòng, tự đóng thẻ và ngoặc, tô cặp thẻ/ngoặc, Ctrl+/ chú thích, Ctrl+F tìm và thay; mỗi tab giữ con trỏ và lịch sử hoàn tác riêng; dòng trạng thái có vị trí con trỏ và lỗi cú pháp JS | | |
| PLAY-02 | Chạy (Ctrl/⌘+Enter), Tự chạy sau khi ngừng gõ; kết quả chạy trong khung cách ly (không đọc được cookie, dữ liệu hay trang Toolkit); dán cả trang HTML đầy đủ cũng chạy được | | |
| PLAY-03 | Console: log, info, cảnh báo, lỗi (kèm tab và số dòng), lỗi promise, file không tải được; lọc Tất cả / Log / Cảnh báo / Lỗi, xóa, thu gọn, giữ 500 dòng gần nhất | | |
| PLAY-04 | Bố cục Chia 2 bên / Trên – Dưới, kéo thanh chia (cả bằng phím mũi tên), chiều rộng Máy tính / 768 / 375, Toàn màn hình, Mở tab mới; điện thoại dùng tab Code / Kết quả / Console | | |
| PLAY-05 | Định dạng code của tab đang mở (Alt+Shift+F, js-beautify) | | |
| PLAY-06 | Thư viện: Bootstrap 5.3.3 và jQuery 3.7.1 có sẵn (chạy cả khi không có mạng), thêm link CSS/JS khác | | |
| PLAY-07 | Tự lưu bản nháp; Lưu (Ctrl/⌘+S), Lưu thành bài mới; tối đa 20 bài: mở, đổi tên, nhân bản, xóa (có xác nhận); hỏi trước khi thay bài chưa lưu; 4 mẫu khởi đầu | | |
| PLAY-08 | Tải về một file .html chạy được mọi nơi (thư viện có sẵn được nhúng vào file); Chia sẻ bằng link chứa code đã nén | | |

### Đã biết / chưa kiểm tra

- Bài lưu trên trình duyệt nên không theo tài khoản sang máy khác và không có trong file xuất dữ liệu Toolkit; dùng Tải về hoặc Chia sẻ.
- Vòng lặp không dừng trong JS có thể làm treo trang.
- Bấm vào trong khung kết quả thì phím tắt của trang (Ctrl+S, Ctrl+Enter) không nhận cho tới khi bấm lại vào ô soạn.
- Link chia sẻ dài hơn khoảng 30.000 ký tự bị từ chối.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| PLAY-P01 | Chặn vòng lặp không dừng (dừng code chạy quá lâu) | Không treo trang khi gõ nhầm | M | | | |
| PLAY-P02 | Thêm thư viện có sẵn (Kendo UI Core, ECharts, Tabulator đã có trong app) | Thử nhanh control của app | S | | | |
| PLAY-P03 | Lưu bài vào tài khoản (database) để dùng trên nhiều máy | Không phải Tải về / Chia sẻ | M | | | |

### Đề xuất thêm của bạn

-

---

## 14a. Tệp & Thư mục (FILES)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| FILES-01 | Thư mục gốc: chọn bằng hộp thoại Windows (máy tính) hoặc hộp chọn trong trang (IIS, chỉ trong `AllowedFolders`); nhiều gốc, đổi tên hiển thị, lên/xuống, gỡ khỏi danh sách (không xóa tệp); báo gốc không truy cập được và cho chọn lại đường dẫn | | |
| FILES-02 | Cây thư mục: bung/thu, biểu tượng theo loại tệp, dung lượng, ẩn `.git`, `node_modules`, `bin`, `obj` và tệp ẩn; chân cây đếm tệp, thư mục, tổng dung lượng; thu gọn tất cả, làm mới; phím mũi tên, Enter; kéo đổi độ rộng; trên điện thoại là ngăn kéo | | |
| FILES-03 | Tìm nhanh tên tệp (Ctrl+P) trong mọi gốc | | |
| FILES-04 | Nhiều tab, breadcrumb, thanh thông tin (loại, dung lượng, ngày sửa, mã hóa, kiểu xuống dòng), thanh trạng thái (dòng, từ, ký tự, Xem/Chỉ đọc) | | |
| FILES-05 | Xem Markdown đã dựng (front matter, ghi chú nổi bật `> [!NOTE]`, checklist, bảng, code tô màu có nút Sao chép, ảnh và link tới tệp khác trong gốc), JSON dạng cây kèm báo lỗi dòng/cột, CSV dạng bảng, ảnh, PDF, text/log/cấu hình tô màu; Word/Excel/nhị phân hiện thông tin và nút mở bằng chương trình mặc định (máy tính) hoặc tải xuống (IIS) | | |
| FILES-06 | Sao chép nội dung, in (chỉ phần nội dung), lưu bản sao (hộp thoại Lưu của Windows) hoặc tải xuống | | |
| FILES-07 | Nhớ lần mở trước: các gốc (trên máy chủ), tab đang mở, tab đang chọn, thư mục đang bung, độ rộng cây (trên trình duyệt) | | |
| FILES-09 | Sửa tệp: hai chế độ Xem / Sửa (phím E); khung soạn có số dòng, tô màu cú pháp, hoàn tác/làm lại, tìm và thay thế (Ctrl+F, Ctrl+H); Markdown có thanh công cụ (đậm, nghiêng, gạch ngang, H1–H3, trích dẫn, code, danh sách, checklist, liên kết, ảnh, đường kẻ) và xem trước bên cạnh cuộn cùng | | |
| FILES-10 | Lưu (Ctrl+S), Hủy thay đổi, Lưu tự động (tắt mặc định, 2 giây sau khi ngừng gõ); "Có thay đổi chưa lưu" / "Đã lưu lúc …"; thanh trạng thái có dòng/cột, số từ, ký tự, chế độ | | |
| FILES-11 | Không mất dữ liệu: hỏi Lưu / Không lưu / Hủy khi đóng tab, báo khi đóng cửa sổ; bản nháp giữ trên trình duyệt và hỏi khôi phục khi mở lại; tệp đổi bên ngoài: chưa sửa thì tự tải lại, đang sửa thì hỏi Tải lại / Ghi đè / So sánh; tệp bị xóa bên ngoài thì đóng tab (hoặc giữ nội dung nếu đang sửa) | | |
| FILES-12 | Giữ nguyên mã hóa (UTF-8 có/không BOM, UTF-16, bảng mã cũ) và kiểu xuống dòng khi lưu; bảng mã cũ không chứa được ký tự mới thì hỏi lưu dạng UTF-8; ghi qua tệp tạm rồi thay, không để tệp dở | | |
| FILES-13 | Quản lý tệp: tạo tệp (mở sẵn ở chế độ Sửa) và thư mục; menu chuột phải / Shift+F10 / nút "…": mở, mở bằng chương trình mặc định hoặc tải xuống, đổi tên (F2), nhân bản ("tên (bản sao)"), sao chép đường dẫn, hiện trong Explorer, xóa (Delete); tab đang mở đi theo khi đổi tên/di chuyển, đóng lại khi xóa | | |
| FILES-14 | Kéo thả trong cây để di chuyển (Ctrl/Alt để sao chép, luôn hỏi lại), kéo tệp và thư mục từ Explorer vào (hỏi trước khi ghi đè) | | |
| FILES-15 | Xóa: vào Thùng rác của Windows (máy tính Windows) hoặc thùng rác của Toolkit (IIS), giữ 30 ngày, khôi phục hoặc xóa hẳn | | |
| FILES-16 | Cây tự cập nhật khi có tệp thêm, xóa, đổi tên từ bên ngoài (máy chủ theo dõi thư mục, trang hỏi thay đổi mỗi 3 giây) | | |
| FILES-17 | Tìm trong nội dung mọi thư mục gốc (Ctrl+Shift+F), kết quả theo tệp, bấm để mở tệp đúng dòng | | |
| FILES-18 | Tệp mở gần đây và tệp ghim (trên trình duyệt): ở màn hình bắt đầu và trong ô tìm nhanh khi chưa gõ | | |
| FILES-19 | Mục lục theo tiêu đề cho Markdown; hiện tệp ẩn; lọc cây theo loại tệp (có nhãn "đang lọc" để bỏ nhanh) | | |
| FILES-20 | Dán ảnh vào Markdown: ảnh lưu vào `assets/` cạnh tệp và chèn sẵn đường dẫn | | |
| FILES-21 | Kiểm tra lỗi ở thanh trạng thái: JSON, YAML sai cú pháp (bấm để nhảy tới dòng), liên kết nội bộ hỏng trong Markdown (đánh dấu trên trang) | | |
| FILES-22 | Xuất Markdown thành tệp HTML độc lập; In / Lưu thành PDF (hộp thoại in của trình duyệt) | | |
| FILES-23 | Lệnh "Tệp: …" trong bảng lệnh Ctrl+K (Ctrl+Shift+P mở bảng lệnh) | | |
| FILES-24 | Máy tính Windows: Toolkit có trong "Open with" của tệp .md (không tự đặt làm mặc định); mở tệp từ Explorer thì hiện trong Tệp & Thư mục, tệp ngoài mọi gốc thì hỏi thêm thư mục chứa nó; cửa sổ app nhớ vị trí và kích thước | | |
| FILES-08 | Bảo mật: chỉ đường dẫn tương đối trong gốc; chặn `..`, đường dẫn tuyệt đối, link/junction ra ngoài, luồng NTFS, tên thiết bị; HTML/SVG trong tệp không bao giờ chạy như trang của Toolkit | | |

### Đã biết / chưa kiểm tra

- Hộp thoại chọn thư mục và "Lưu bản sao" của Windows, mở bằng chương trình mặc định: chưa thử trên Windows (môi trường kiểm tra là Linux, dùng hộp chọn trong trang).
- Thùng rác của Windows, "Hiện trong Explorer": chưa thử trên Windows (bản kiểm tra trên Linux dùng thùng rác của Toolkit).
- Thư mục gốc bị xóa rồi tạo lại khi app đang chạy: trên Windows trang tự nạp lại cả cây; trên Linux phải bấm Làm mới.
- Vị trí và kích thước cửa sổ app: cửa sổ chỉ nhận kích thước cố định ở lần mở đầu tiên, sau đó profile Edge/Chrome của app tự nhớ; chưa kiểm tra trên Windows.
- "Open with" cho tệp .md (đăng ký trong HKCU khi cài, gỡ khi gỡ cài đặt) và mở tệp từ Explorer khi app đang chạy: chưa thử trên Windows; phần mở trang `/files.html?open=` đã thử trên bản máy tính Linux.

### Đề xuất thêm của bạn

-

---

## 15. So sánh cấu trúc DB (SCMP)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| SCMP-01 | Hai form kết nối Nguồn / Đích dùng chung: kiểm tra kết nối, chọn database, menu "Gần đây" (không lưu mật khẩu), "Tin cậy chứng chỉ" mặc định tắt và có cảnh báo | | |
| SCMP-02 | Nút So sánh chỉ mở khi cả hai kết nối đã kiểm tra; báo khi Nguồn trùng Đích; "Đổi chiều" | | |
| SCMP-03 | Phạm vi, loại đối tượng, giảm nhiễu, mã ánh xạ trong "Tùy chọn nâng cao" (nhớ lựa chọn, có "Đặt lại mặc định") | | |
| SCMP-04 | So sánh bằng DacFx, có tiến trình và nút hủy | | |
| SCMP-05 | Danh sách khác biệt có bộ lọc, chọn/bỏ từng đối tượng đưa vào script, xem chi tiết khác biệt; J / K đi giữa đối tượng | | |
| SCMP-06 | Script có số dòng, tô đỏ lệnh xóa (DROP, DROP COLUMN), đếm lệnh, "Đến lệnh xóa kế" | | |
| SCMP-07 | Tải về hoặc sao chép script; có lệnh xóa thì phải xác nhận trong hộp liệt kê các lệnh | | |

### Đã biết / chưa kiểm tra

- Môi trường thử không có SQL Server: mọi lời gọi được giả lập; chưa chạy với DacFx thật trong lần làm lại này.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| SCMP-P01 | **Lưu cặp so sánh** (ví dụ "DEV → UAT dự án A") gồm hai kết nối và tùy chọn; không lưu mật khẩu | So sánh lặp lại một chạm | S | | | |
| SCMP-P02 | **Lịch sử so sánh**: thời điểm, số khác biệt, xem lại script | Theo dõi thay đổi qua các đợt release | M | | | |
| SCMP-P03 | **Xuất báo cáo khác biệt** (HTML/Excel) để gửi review | Review trước khi deploy | M | | | |
| SCMP-P04 | **So sánh dữ liệu** của bảng danh mục (cấu hình, tham số) giữa hai DB | Lệch dữ liệu cấu hình rất hay gặp | L | | | |
| SCMP-P05 | **Chạy script lên Đích** ngay trong app (xác nhận nêu từng lệnh, có giao dịch và ghi nhật ký) | Không phải mở SSMS; rủi ro cao nên cần bạn quyết | L | | | |

### Đề xuất thêm của bạn

-

---

## 16. Bắt câu lệnh SQL (SQLP)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| SQLP-01 | Kết nối dùng form chung (kiểm tra quyền, "Gần đây") | | |
| SQLP-02 | **Ghi phiên** bằng Extended Events: xác nhận trước khi ghi (nêu máy chủ, database, số phút tự dừng), đếm ngược tự dừng | | |
| SQLP-03 | **Xem nhanh**: các thủ tục chạy gần đây, xem định nghĩa | | |
| SQLP-04 | Bộ lọc nâng cao: người dùng, máy trạm, ứng dụng, thời gian tối thiểu, loại sự kiện; ngưỡng cam/đỏ | | |
| SQLP-05 | Kết quả mới nhất ở trên; chip Tất cả / Chậm / Lỗi; tìm; số liệu theo danh sách đang hiện | | |
| SQLP-06 | "Gộp theo đối tượng": số lần gọi, trung bình, chậm nhất, tổng, lỗi | | |
| SQLP-07 | Panel chi tiết bên phải; J / K đi giữa dòng | | |
| SQLP-08 | Tạm dừng cập nhật, "N dòng mới · Hiện ngay", xóa danh sách, che dữ liệu nhạy cảm, xuất kết quả | | |

### Đã biết / chưa kiểm tra

- Môi trường thử không có SQL Server: mọi lời gọi được giả lập; chưa chạy phiên Extended Events thật trong lần làm lại này.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| SQLP-P01 | **Lưu phiên ghi** để mở lại sau | Phân tích sau, so trước/sau khi tối ưu | M | | | |
| SQLP-P02 | **So sánh hai phiên** (đối tượng nào chậm đi, gọi nhiều hơn) | Đo hiệu quả của bản sửa | M | | | |
| SQLP-P03 | **Định dạng lại câu SQL** trong panel chi tiết, tô màu cú pháp | Câu dài dễ đọc | S | | | |
| SQLP-P04 | **Thay tham số** vào câu lệnh để chạy lại được (sinh câu `EXEC` đầy đủ) | Tái hiện lỗi nhanh | M | | | |
| SQLP-P05 | **Xem kế hoạch thực thi** (execution plan) của câu chậm | Tìm nguyên nhân chậm | L | | | |

### Đề xuất thêm của bạn

-

---

## 17. Tài khoản (ACC)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| ACC-01 | Đăng nhập 2 cách trên một thẻ: tài khoản Jira (luôn mở đầu tiên) và tài khoản Toolkit, có nút "Đăng ký" (mở form đăng ký ngay trên thẻ, không tải lại trang) và "Ghi nhớ đăng nhập". Tài khoản Jira vào thẳng màn **Yêu cầu** (hoặc trang đang mở dở), logo và địa chỉ gốc cũng về đó | | |
| ACC-02 | Trang trước đăng nhập: logo, đồng hồ, thời tiết, đổi ngôn ngữ và giao diện, hình nền động | | |
| ACC-03 | Xác thực hai lớp bằng ứng dụng (mã QR, mã khôi phục, tắt/đặt lại) | | |
| ACC-04 | Hồ sơ: tên đăng nhập, email (chỉ xem), ảnh đại diện kéo thả (tối đa 5 MB), tùy chọn hình nền động và khoảng cách dòng | | |
| ACC-05 | Đổi mật khẩu (tài khoản Jira không có các tab mật khẩu và hai lớp) | | |
| ACC-06 | Dữ liệu cá nhân: tải về, xóa tài khoản (xóa mọi dữ liệu của mình và ảnh) | | |
| ACC-07 | Trang Khóa tài khoản, trang Không có quyền (có nút "Đăng nhập bằng Jira") | | |
| ACC-08 | Trang Chính sách riêng tư (nội dung hiện là câu mẫu) | | |

### Đã biết / chưa kiểm tra

- Chưa có máy chủ gửi email nên không có "Quên mật khẩu" và không đổi được email.
- Tài khoản ToolboxWeb không dùng được trang Jira; tài khoản Jira là một tài khoản riêng.
- Role `Developer` chưa có tác dụng vì app chưa bật roles.

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| ACC-P01 | **Kết nối Jira vào tài khoản ToolboxWeb** (một tài khoản dùng cả ghi chú lẫn Jira) | Không phải chọn giữa hai kiểu đăng nhập | M | | | |
| ACC-P02 | **Quên mật khẩu** và đổi email (cần cấu hình SMTP) | Tự lấy lại tài khoản | M | | | |
| ACC-P03 | **Tên hiển thị** riêng (khác tên đăng nhập) dùng trong lời chào và avatar | Thân thiện hơn | S | | | |
| ACC-P04 | **Các phiên đăng nhập đang mở**, đăng xuất khỏi mọi thiết bị | An toàn khi quên đăng xuất máy lạ | M | | | |
| ACC-P05 | Viết **nội dung thật cho trang Chính sách riêng tư** (dữ liệu nào lưu ở đâu, thời tiết dùng vị trí thế nào) | Trang hiện là câu mẫu | S | | | |
| ACC-P06 | **Bật roles** (Admin, Developer) và trang quản lý người dùng đơn giản | Mở trang dev ngoài Development, quản trị tài khoản | M | | | |

### Đề xuất thêm của bạn

-

---

## 18. Trang dành cho người phát triển (DEV)

### Chức năng đang có

| Mã | Chức năng | Đánh giá | Ghi chú của bạn |
|---|---|---|---|
| DEV-01 | Bảng mẫu component: tab Nền tảng (màu, chữ, khoảng cách, nút, ô nhập, nhãn, chip, dòng, trạng thái, thông báo, xác nhận, panel bên, icon) và các tab theo nhóm control | | |
| DEV-02 | Danh mục 68 component kèm giấy phép và trạng thái (Dùng được / Có sẵn / Phụ thuộc thương mại / Không có trong Kendo Core) | | |
| DEV-03 | Kendo Demo: 4 tab, danh sách mẫu, Window, Validator, ghi chú khi widget không có trong bộ Kendo | | |
| DEV-04 | Tabulator Demo: sửa trực tiếp, lưu theo lô, xóa có xác nhận, trạng thái tải/lỗi/trống | | |
| DEV-05 | Chỉ mở ở Development (nơi khác trả 404) | | |

### Đề xuất

| Mã | Đề xuất | Lợi ích | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| DEV-P01 | Chuyển các thẻ demo cũ còn chữ viết thẳng trong view sang khóa ngôn ngữ | Đồng bộ với phần còn lại | S | | | |
| DEV-P02 | Thêm mẫu **trang danh sách** và **luồng 3 bước** chạy được vào Bảng mẫu | Làm màn hình mới nhanh và đúng chuẩn | M | | | |

### Đề xuất thêm của bạn

-

---

## 19. Màn hình hoặc công cụ mới (NEW)

| Mã | Đề xuất | Nội dung chính | Công sức | Chọn | Ưu tiên | Ghi chú của bạn |
|---|---|---|---|---|---|---|
| NEW-01 | **Hộp công cụ cho dev** (nhóm DEV hoặc CÔNG CỤ) | Định dạng/kiểm tra JSON, XML, SQL; Base64; mã hóa URL; giải mã JWT; tạo GUID; đổi Unix time ↔ ngày giờ; so sánh hai đoạn văn bản (diff, đã có: mục 13); thử biểu thức regex. Tất cả chạy trong trình duyệt, không gửi dữ liệu ra ngoài | M–L | | | |
| NEW-02 | **Lịch tổng hợp** | Một lịch tháng/tuần gồm việc cần làm, hạn subtask Jira, phiên tập trung (FullCalendar đã có sẵn trong app) | M | | | |
| NEW-03 | **Báo cáo tuần / timesheet** | Giờ log Jira theo ngày và theo issue, việc đã xong, phút tập trung; xuất Excel hoặc sao chép văn bản gửi báo cáo | M | | | |
| NEW-04 | **Ghi giờ Jira (worklog)** dùng chung | Một hộp "Log giờ" dùng ở Jira Dashboard, Quản lý công việc, Hẹn giờ (JDASH-P06, JBOARD-P01, FOCUS-P01); xác nhận trước khi ghi | L | | | |
| NEW-05 | **Tổng quan nhóm (Jira)** | Tải công việc và giờ log của từng thành viên (cần quyền Jira) | L | | | |
| NEW-06 | **Trang Cài đặt** | Gom mọi tùy chọn (hiển thị, ngôn ngữ, giờ làm mỗi ngày, ngày lễ, mục tiêu tập trung, nhắc việc) về một chỗ, lưu theo tài khoản (APP-P02, APP-P06) | M | | | |

### Đề xuất thêm của bạn

-

---

## 20. Đề xuất thêm của bạn (chung)

Ghi ở đây những ý không thuộc màn hình nào, hoặc vấn đề bạn gặp khi dùng hằng ngày.

-
-
-

---

## 21. Tổng hợp và chia giai đoạn

*Mình sẽ điền mục này sau khi bạn đánh giá và push file lên: gom các dòng được chọn, xếp theo ưu tiên của bạn, công sức và phụ thuộc giữa các việc (ví dụ APP-P06 Ngày lễ đi trước JDASH-P02 và JAUTO-P01; NEW-04 Ghi giờ Jira đi trước JDASH-P06, JBOARD-P01, FOCUS-P01).*

| Giai đoạn | Việc | Ghi chú |
|---|---|---|
| | | |
