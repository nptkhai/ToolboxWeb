# Màn hình Lập lịch: quyết định, quy tắc và cách thử

Lập ngày 23/12/2026. Đã làm xong và kiểm bằng dữ liệu giả; phần đọc đã đối chiếu với Jira thật. **Chưa ghi gì lên Jira thật**: chủ dự án tự thử theo mục 6.

Nguồn: mô tả của chủ dự án, mockup `LapLich.html`, và số liệu Jira thật (chỉ `GET`, chỉ đếm).

## 1. Quyết định của chủ dự án (23/12/2026)

| Câu hỏi | Quyết định |
|---|---|
| 3 tab như mockup hay một bảng? | **Một bảng tuần.** "Xếp tự động" và "Dồn lịch" là 2 nút, kết quả hiện ngay trên bảng |
| Khi nào ghi lên Jira? | **Nháp rồi ghi một lần**, sau khi xác nhận từng thay đổi |
| Hạn issue cha | **Chỉ điền mới hoặc lùi muộn**, không kéo sớm. Mỗi issue cha có ô chọn; cha của người khác mặc định không chọn |
| Tab "Sắp xếp công việc tự động" ở màn Quản lý công việc | **Đã gỡ**, thay bằng liên kết sang màn này |

## 2. Lịch là gì

Ngày của một subtask **chính là hạn (Due date) trên Jira**; không có bảng dữ liệu riêng. Hệ quả:

- Dời việc quá hạn sang ngày mới thì Jira không còn báo trễ. Hộp xác nhận ghi rõ điều này.
- Việc còn mở mà hạn đã qua nằm **đúng ngày đã xếp** trên lưới khi đang xem tuần đó, có nhãn đỏ "Trễ N ngày", vẫn kéo sang ngày khác được. Việc trễ của tuần khác nằm ở nhóm "Quá hạn" bên trái (chủ dự án góp ý ngày 23/12/2026; bản đầu gom hết sang trái nên ngày đã qua trông như trống).
- Khóa ngày và cài đặt chỉ nằm trong trình duyệt (`toolbox.jiraSchedule.prefs.v1:<hash>`), không theo sang máy khác.

Hiển thị thẻ và khóa (chủ dự án góp ý ngày 24/12/2026):

- Việc trễ và việc khóa có nhãn kèm icon, màu nhạt theo giao diện chung; vừa trễ vừa khóa thì giữ nền đỏ nhạt và hiện cả hai nhãn. Việc xong còn một dòng, vẫn đủ menu và ô chọn.
- Nút khóa trên thẻ **lún xuống** khi đã khóa, không đổi màu (`--shadow-pressed`).
- Mỗi ngày chỉ có một nút: "Khóa tất cả" khi còn việc chưa xong chưa khóa, khóa hết rồi thì là "Mở khóa tất cả". Cột hẹp chỉ còn icon.
- "Hủy tất cả khóa" xóa khóa của **mọi tuần**, có hỏi lại, chỉ hiện khi đang có khóa. Ngày đã xếp không đổi. Khóa không nằm trong các bước hoàn tác.

## 3. Khác với mô tả và mockup

| Mô tả / mockup | Bản thật | Lý do |
|---|---|---|
| Popup kiểm tra tạo subtask trước khi xem trước | Chỉ là nháp, tạo ở bước ghi cuối | Hủy xem trước thì subtask đã nằm trên Jira, Toolkit không xóa được |
| Việc không còn chỗ bị bỏ qua | Liệt kê "chưa xếp được" kèm lý do | Không để mất việc |
| Quỹ giờ tuần, số tuần không có tác dụng | Có tác dụng, tối đa 4 tuần | |
| Hôm nay luôn 8 giờ | Chỉ xếp vào số giờ làm việc còn lại | Mở lúc 16:00 không xếp thêm 8 giờ |
| Xếp cả ngày lễ | Có danh sách ngày nghỉ (điền sẵn 01/01, 30/04, 01/05, 02/09) | Tết, Giỗ Tổ và ngày phép nhập tay |
| Thẻ khóa vẫn kéo được | Khóa ở mọi nơi | |
| `To Do` → `Done` | Đi theo bước Jira cho phép, chọn `Done` thì log giờ trước | Như màn Yêu cầu |
| Dồn lịch chỉ trong tuần | Hết chỗ thì sang tuần sau, có thể kèm việc quá hạn | |
| Không nói thứ tự trong một nhóm ưu tiên | Việc đang làm → hạn issue cha → độ ưu tiên → hạn cũ → mã | Không để việc mới chen lên việc đang dở |

## 4. Quy tắc (`Content/js/jira-schedule-rules.js`)

- Việc đã khóa không đổi ngày ở cả hai cách xếp, kể cả khi được chọn riêng, và vẫn chiếm giờ của ngày đó. Khóa hoặc mở khóa khi ngăn Xếp tự động đang mở thì phần xem trước được tính lại (`planner.refresh`).
- "Không lấy việc của các tuần trước" (24/12/2026, chủ dự án yêu cầu; `skipEarlier`): bỏ qua việc chưa xong có ngày trước **tuần của ngày bắt đầu xếp**. Mặc định tắt.

- **Tải một ngày:** việc xong tính giờ đã log, việc mở tính ước tính trừ đã log.
- **Ngày đã qua:** ghi riêng giờ đã xong và giờ còn trễ ("Xong 0h · Trễ 9h"). Giờ của tuần tính cả việc trễ thuộc tuần đó.
- **Xếp tự động:** đi theo 4 nhóm (subtask chọn riêng, dự án ưu tiên, quá hạn, còn lại), đặt mỗi việc vào ngày sớm nhất còn chỗ trong giới hạn ngày và quỹ tuần. Việc dài hơn một ngày được đặt riêng một ngày.
- **"Quá hạn":** subtask quá hạn mà chưa làm; hoặc issue cha quá hạn hay tạo quá N ngày mà chưa tới `Ready To Test`.
- **Dồn lịch, đẩy về sau:** theo thứ tự ngày, chỉ lùi muộn, việc trước đẩy việc sau.
- **Dồn lịch, chỉ dời phần dư:** ngày đủ chỗ giữ nguyên; ngày quá tải chuyển bớt việc chưa bắt đầu và ít gấp nhất.
- **Không đổi ngày tự động:** việc đã khóa, việc ở trạng thái chờ, việc chưa có ước tính.
- **Hạn issue cha:** hạn muộn nhất của mọi subtask đang mở, tính cả của người khác (máy chủ chỉ trả về ngày, không liệt kê).

Bất biến được kiểm tự động trên 1.500 tuần ngẫu nhiên: mỗi việc ở đúng một nơi, không vượt giới hạn, không dùng ngày nghỉ hay ngày đã qua, việc khóa không đổi, chạy lại cho cùng kết quả.

## 5. Ghi lên Jira

Thứ tự: tạo subtask (rồi chuyển issue cha sang `In Developing`) → hạn và ước tính của subtask → hạn issue cha, tính lại theo phần đã ghi được.

- Trước mỗi lần ghi, máy chủ đọc lại issue. Hạn trên Jira đã khác lúc trang đọc thì báo "vừa đổi thành …" và không ghi đè.
- Mất câu trả lời khi đặt hạn: đọc lại để biết đã ghi chưa. Đặt lại cùng một hạn không gây hại.
- Mất câu trả lời khi tạo subtask: phải kiểm tra lại trên Jira trước, như màn Yêu cầu.
- Ước tính chỉ ghi khi subtask chưa có ước tính.
- Dòng lỗi vẫn nằm trong bản nháp. Mỗi issue ghi được có một dòng trong lịch sử hoạt động.

## 6. Chủ dự án tự thử trên Jira thật

Lệnh ghi hạn (`PUT /rest/api/2/issue/{key}`) đã dùng ở màn Quản lý công việc. Phần **ghi ước tính** là mới và chưa chạy trên Jira thật.

1. Mở `/schedule.html`: việc trễ trên lưới cộng với nhóm "Quá hạn", và nhóm "Chưa có hạn", khớp với Jira.
2. Kéo một subtask sang ngày khác, bấm **Ghi lên Jira**. Trên Jira: hạn đổi đúng; issue cha chỉ đổi hạn khi bạn để ô chọn.
3. Kéo ngược lại và ghi lần nữa để trả hạn cũ. Hạn issue cha không tự kéo sớm lại, cần thì sửa trên Jira.
4. Nhập ước tính cho một subtask chưa có rồi ghi. Trên Jira: Original Estimate và Remaining Estimate đều đúng.
5. Kéo một issue chưa có subtask vào lịch rồi ghi. **Tạo rồi thì Toolkit không xóa được**, nên chọn việc bạn thật sự sắp làm.
6. Bấm **Xếp tự động**, xem kết quả, bấm **Hoàn tác**: mọi thứ về như cũ, Jira không đổi.

## 7. Giới hạn đã biết

- Ngăn chi tiết có tab Subtask, Issue cha, Workflow với tệp đính kèm và bình luận, dùng chung với các màn Jira khác (25/12/2026, `AGENTS.md`). Chỉ chọn thẻ mà chưa mở ngăn thì không đọc gì từ Jira.
- Log nhiều ngày vẫn theo giới hạn của WorklogPRO: ngày 23/12/2026 tài khoản chủ dự án chỉ log lùi được 1 ngày, trừ dự án có vai trò `Re-logtime` (đọc bằng `GET`). Thẻ cũ hơn phải đổi ngày log.

- Không chia một việc ra nhiều ngày, không kéo trực tiếp giữa hai tuần (dùng "Sửa ngày").
- Xem lại được 4 tuần trước; việc đã xong lấy trong 30 ngày gần nhất.
- Khung giờ ca chỉ dùng cho màn này. Hộp Log giờ vẫn dùng 08:00–12:00 và 13:30–17:30.
- Bản Web và Server đã thử với dữ liệu giả; **chưa thử bản Desktop**.
