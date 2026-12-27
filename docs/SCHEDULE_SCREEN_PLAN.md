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

Bổ sung giờ cho ngày đã qua (chủ dự án duyệt ngày 25/12/2026). Trước đó ngày đã qua không nhận việc nào; bỏ chặn hẳn thì "Xếp tự động" lại kéo việc đi và có thể xếp vào ngày không còn log được:

- **Giờ của ngày đã qua lấy từ log thật** ("Đã log 8h"), không cộng theo hạn của việc đã xong. Ví dụ ngày 23/12/2026: theo hạn là 6,5h, theo log là 8h, vì một subtask đã xong không có hạn. Rê chuột vào số giờ để xem log của việc không nằm ở ngày đó.
- **Ngày đã qua nhận việc khi đủ 3 điều kiện:** là ngày làm việc, dự án của việc đó còn cho log vào ngày đó, và ngày còn thiếu giờ. Không nhận thì nói rõ lý do. Issue chưa có subtask thì chưa xếp vào ngày đã qua được.
- **"Chờ log":** việc chưa xong nằm ở ngày như vậy. Hai cách xếp không dời việc này, trừ khi bỏ chọn "Giữ ngày của … việc chờ log" (ô này luôn được chọn lại khi mở, để không quên).
- **"Đã log đủ":** đã log hết ước tính mà chưa chuyển trạng thái. Hai cách xếp cũng không dời, vì không còn gì để làm.
- **Nút "Bổ sung giờ":** liệt kê việc còn log được vào ngày đó, việc trễ của ngày đã hết hạn log đứng trước. Nhãn "Vừa giờ còn thiếu" chỉ là gợi ý; Toolkit không tự chọn, vì chỉ bạn biết hôm đó đã làm gì.
- **Chỉ hộp Log giờ ghi việc bổ sung lên Jira:** log, rồi hạn, rồi trạng thái. "Ghi lên Jira" bỏ qua các việc này, để không có hạn trong quá khứ mà thiếu log.
- **Nhắc trước khi hết hạn log:** ngày đã qua còn thiếu giờ, và hôm nay khi tới ngày làm việc kế tiếp thì không log lùi được nữa (với giới hạn 1 ngày thì là mỗi thứ Sáu).

Hiển thị thẻ và khóa (chủ dự án góp ý ngày 24/12/2026):

- Việc trễ và việc khóa có nhãn kèm icon, màu nhạt theo giao diện chung; vừa trễ vừa khóa thì giữ nền đỏ nhạt và hiện cả hai nhãn. Việc xong còn một dòng, vẫn đủ menu và ô chọn.
- **Khóa là nút chọn hai ô Mở | Khóa** (chủ dự án đổi ngày 25/12/2026, thay kiểu "nút lún"), giống bộ chọn Ngày / Tuần / Tháng ở Thống kê. Có ở thẻ, đầu mỗi ngày, thanh chọn nhiều và ngăn chi tiết; phím P đổi qua lại cho thẻ đang chọn.
- Ngày hoặc nhóm thẻ mới khóa một phần: không ô nào được chọn, chú thích ghi "Đã khóa 2/5 việc".
- Cột hẹp: đầu ngày chỉ còn icon; nút trên thẻ hiện ở góc dưới khi rê chuột, để mã issue không bị che. Màn cảm ứng có cột hẹp thì khóa bằng menu "…" hoặc trong ngăn chi tiết.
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
- **Ngày đã qua:** ghi riêng giờ đã log, giờ chờ log và giờ còn trễ ("Đã log 2h · Chờ log 5h"). Giờ của tuần và quỹ tuần khi xếp tính theo giờ đã log, cộng việc chưa xong thuộc tuần đó. Chưa đọc được log thì tính theo hạn như trước ("Xong 0h") và ngày đã qua không nhận việc.
- **Còn thiếu của một ngày** = giờ một ngày − đã log − chờ log (`pastRoom`). Việc dài hơn số giờ còn thiếu vẫn kéo vào được, cột báo "Quá …".
- **Giữ lại tối đa 7 ngày** (`HOLD_DAYS`), kể cả dự án không giới hạn log lùi: việc cũ hơn coi là chưa làm. Việc do bạn tự xếp vào thì không tính mốc này.
- **Xếp tự động:** đi theo 4 nhóm (subtask chọn riêng, dự án ưu tiên, quá hạn, còn lại), đặt mỗi việc vào ngày sớm nhất còn chỗ trong giới hạn ngày và quỹ tuần. Việc dài hơn một ngày được đặt riêng một ngày.
- **"Quá hạn":** subtask quá hạn mà chưa làm; hoặc issue cha quá hạn hay tạo quá N ngày mà chưa tới `Ready To Test`.
- **Dồn lịch, đẩy về sau:** theo thứ tự ngày, chỉ lùi muộn, việc trước đẩy việc sau.
- **Dồn lịch, chỉ dời phần dư:** ngày đủ chỗ giữ nguyên; ngày quá tải chuyển bớt việc chưa bắt đầu và ít gấp nhất.
- **Không đổi ngày tự động:** việc đã khóa, việc ở trạng thái chờ, việc chưa có ước tính, việc chờ log hoặc đã log đủ ở ngày đã qua.
- **Hạn issue cha:** hạn muộn nhất của mọi subtask đang mở, tính cả của người khác (máy chủ chỉ trả về ngày, không liệt kê).

Bất biến được kiểm tự động trên 1.500 tuần ngẫu nhiên: mỗi việc ở đúng một nơi, không vượt giới hạn, không dùng ngày nghỉ hay ngày đã qua, việc khóa, việc chờ log và việc đã log đủ không đổi, chạy lại cho cùng kết quả.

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
7. Ở một ngày đã qua còn thiếu giờ, bấm **Bổ sung giờ**, chọn việc đã làm hôm đó, bấm **Xếp và log giờ**. Trên Jira: log nằm đúng ngày, hạn subtask đổi theo ngày log. Trên bảng: "Đã log" tăng đúng số giờ vừa log.

## 7. Giới hạn đã biết

- Ngăn chi tiết có tab Subtask, Issue cha, Workflow với tệp đính kèm và bình luận, dùng chung với các màn Jira khác (25/12/2026, `AGENTS.md`). Chỉ chọn thẻ mà chưa mở ngăn thì không đọc gì từ Jira.
- Giới hạn log lùi đếm theo ngày lịch, như hộp Log giờ. Kỳ log bị khóa trong WorklogPRO không được đọc: khi đó Jira từ chối log và hộp Log giờ báo lỗi.
- Log nhiều ngày vẫn theo giới hạn của WorklogPRO: ngày 23/12/2026 tài khoản chủ dự án chỉ log lùi được 1 ngày, trừ dự án có vai trò `Re-logtime` (đọc bằng `GET`). Thẻ cũ hơn phải đổi ngày log.

- Không chia một việc ra nhiều ngày, không kéo trực tiếp giữa hai tuần (dùng "Sửa ngày").
- Xem lại được 4 tuần trước; việc đã xong lấy trong 30 ngày gần nhất.
- Khung giờ ca chỉ dùng cho màn này. Hộp Log giờ vẫn dùng 08:00–12:00 và 13:30–17:30.
- Bản Web và Server đã thử với dữ liệu giả; **chưa thử bản Desktop**.
