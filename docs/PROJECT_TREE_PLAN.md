# Màn hình Cây dự án: quyết định, quy tắc và cách thử

Lập ngày 24/12/2026. Đã làm xong và kiểm bằng dữ liệu giả; phần đọc đã đối chiếu với Jira thật. **Chưa tạo issue nào trên Jira thật**: chủ dự án tự thử theo mục 6.

Nguồn: mô tả của chủ dự án, mockup `DuAn.html`, và số liệu Jira thật (chỉ `GET`).

## 1. Quyết định của chủ dự án (24/12/2026)

| Câu hỏi | Quyết định |
|---|---|
| Cây lấy từ API BigPicture hay dựng từ Jira? | **Dựng từ Jira**: subtask, Epic Link, liên kết "is parent of". API BigPicture trả 500 với token (`docs/JIRA_API.md`) |
| Tạo gì ở đâu? | Chỉ issue và subtask, ở nơi hợp lệ (mục 3). Không tạo Epic |
| Loại issue được chọn | Mọi loại Jira cho phép trong dự án; Task, Story, Bug đứng đầu |
| Tiện ích thêm | Chuyển trạng thái, log giờ, ẩn việc đã xong, mở từ màn khác |

## 2. Quy tắc dựng cây (`Content/js/jira-tree-rules.js`)

Cha của một mục, theo thứ tự: issue cha của subtask → Epic Link → liên kết "is child of" → gốc dự án. Chỉ tính cha nằm trong cùng dự án.

- Epic Link và liên kết trỏ hai nơi khác nhau: theo Epic Link; liên kết vẫn hiện ở bảng Liên kết.
- Nhiều cha qua liên kết: lấy cha đầu tiên. Liên kết vòng: cắt ở mục đọc được trước.
- Epic ở dự án khác, hoặc issue cha không đọc được: đặt ở gốc dự án và chi tiết nói rõ.
- Issue theo thứ tự Rank của Jira (có thể khác thứ tự kéo tay trong BigPicture), subtask theo số.
- Mỗi mục có mặt **đúng một lần**; test tự động kiểm trên 500 dự án ngẫu nhiên.

## 3. Nhánh nào tạo được gì

| Đang chọn | Tạo được | Số liệu Jira thật |
|---|---|---|
| Gốc dự án | Issue (không thuộc Epic nào) | Khoảng 5% issue không có Epic |
| Epic | Issue, subtask | 1.145 trong 4.000 subtask mới nhất gắn thẳng vào Epic |
| Issue (mọi loại) | Subtask | |
| Subtask | Không | |

Epic tạo được cả subtask là **khác mô tả ban đầu**; đổi ở hàm `creation` trong tệp quy tắc. Dự án có màn tạo không có trường Epic Link (ví dụ phòng ban) thì khóa "Tạo issue" dưới Epic và nói lý do.

## 4. Khác với mockup

| Mockup | Bản thật | Lý do |
|---|---|---|
| Có "Tạo Epic" ở gốc | Không có | Quyết định ở mục 1 |
| Mã subtask kiểu `LYTCM-12-1` | Mã Jira cấp | |
| Số Epic / issue / subtask trong ô chọn dự án | Không có | Phải đọc cả 257 dự án |
| Biểu mẫu tạo nằm trong cột phải | Hộp thoại, như các màn Jira khác | Cùng một cách xác nhận trước khi ghi |
| Có trường Hợp đồng | Không có | Là trường riêng của Jira, hiện chưa đọc |

## 5. Đọc và ghi

- Epic và issue đọc trước, cây hiện ngay; subtask đọc tiếp ở nền. Mỗi trang 1.000 mục, tối đa 4 trang cùng lúc, tối đa 20.000 mục.
- Đo thật ngày 24/12/2026: LYTCM 984 mục 1,7 giây; NTTM 3.035 mục 4,7 giây; MAINTDEPT 11.156 mục 4,7 giây; EMSPRO2 14.117 mục 9,6 giây. Số mục trên cây khớp số Jira báo ở cả bốn dự án.
- Tạo issue: máy chủ kiểm lại dự án, Epic và màn tạo ngay trước khi ghi. Mất câu trả lời thì tìm issue của mình cùng tiêu đề có số lớn hơn số cuối lúc mở hộp, theo chỉ mục tìm kiếm **và** đọc thẳng 20 mã kế tiếp. Không thấy thì phải đánh dấu đã xem trên Jira mới tạo lại được.
- Nhánh ghim, dự án mở lần cuối, độ rộng cây nằm trong trình duyệt (`toolbox.jiraTree.prefs.v1:<hash>`), không theo sang máy khác.

- Chi tiết nhánh có thêm tệp đính kèm (dưới mô tả) và bình luận kèm ô viết (cuối trang), dùng chung với các màn Jira khác (25/12/2026, `AGENTS.md`). Không chia tab Subtask / Issue cha, vì mỗi lần chỉ xem một issue và nhánh cha ở ngay một lần bấm.

## 6. Cách thử trên Jira thật

1. Mở Cây dự án, chọn một dự án test, so vài nhánh với BigPicture.
2. Chọn một Epic test → Tạo issue → loại Task, tiêu đề dễ nhận. Mở issue trên Jira: đúng dự án, Epic Link đúng Epic, người thực hiện là bạn.
3. Ở issue vừa tạo → Tạo subtask.
4. Ở gốc dự án → Tạo issue: issue không có Epic Link.

Toolkit không có lệnh xóa issue: dọn dữ liệu thử trên Jira.
