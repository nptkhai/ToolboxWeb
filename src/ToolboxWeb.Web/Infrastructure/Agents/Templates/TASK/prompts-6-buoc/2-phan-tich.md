# Bước 2 - Phân tích và nghiệp vụ

Mục tiêu: chỉ ra đúng chỗ trong mã nguồn, chia việc, và hỏi người dùng đúng những gì chỉ họ biết. Chưa đề xuất cách sửa.

Lệnh `bước 2 hỏi lại` thì chỉ làm mục "Khi người dùng hỏi lại".

## 1. Khảo sát

Giao cho `khao-sat`, mỗi repo một lượt, kèm tiêu chí nghiệm thu và câu cần tìm. Dùng phiếu bàn giao để ghi `02-analysis-and-plan.md`:

- `Affected Entry Point`: tên màn hình, mã màn hình hoặc route, lớp, hàm.
- `Impact Evidence`: một luồng chính từ giao diện tới dữ liệu, mỗi chặng `tệp:dòng`. `Confirmed Impact` có bằng chứng, `Candidate Impact` là nghi ngờ, `Regression Boundary` là chức năng khác dùng chung.
- Thiếu định nghĩa thủ tục, view hay bảng ở nơi `AGENTS.md` chỉ định thì hỏi thành một câu `DEC-xx`, không đoán.
- Trả lời từng `UQ-xx` nếu có, kèm bằng chứng.

## 2. Subtask và giờ

Xem subtask của issue trên Jira. Issue đã có subtask và mọi subtask đều có ước lượng: bỏ qua mục này, ghi một dòng ở `Timeline`.

Còn lại, tạo `06-subtasks.md` đúng khuôn:

```markdown
# <MÃ> - Proposed Subtasks

| Title | Work | Points | Hours | Reason |
|---|---|---|---|---|
| <tiêu đề ngắn, không ghi mã issue> | <việc phải làm, xong khi nào> | 2 | 4 | <vì sao> |
```

- Chấm `Points` 1 đến 5 theo độ khó: 1 sửa chữ hoặc cấu hình; 2 sửa một chỗ đã rõ; 3 sửa vài chỗ trong một luồng; 4 nhiều lớp hoặc có database; 5 nhiều màn hình hoặc chưa rõ hết.
- Đổi ra giờ bằng cách so với tối đa 8 subtask tương tự đã xong trong cùng dự án, nếu đọc được từ Jira; ghi mã đã so vào `Reason`. Không có thì dùng khoảng 1, 2–3, 4–5, 6–7, 8.
- **Mỗi subtask tối đa 8 giờ.** Nhiều hơn thì chia theo phần bàn giao được riêng, không chia theo ngày.
- Có subtask mà thiếu ước lượng: ghi mã subtask ở đầu `Title` và chỉ đề xuất giờ.
- Chỉ đề xuất. Người dùng tự tạo trên Jira.

## 3. Câu hỏi nghiệp vụ

Chỉ hỏi khi đủ cả hai:

1. Câu trả lời làm đổi điều người dùng cuối nhìn thấy, dữ liệu được lưu, hoặc phạm vi công việc.
2. Không tìm được trong Jira, tài liệu, hồ sơ hay mã nguồn.

Không hỏi về đặt tên, cấu trúc code, thư viện: AI tự chọn ở bước 3 và ghi lý do. Nhiều hơn 5 câu thì xem lại và gộp các câu cùng một ý.

Mỗi câu một khối trong `Decision Record` → `Decision Questions`, đúng khuôn này:

```markdown
#### DEC-01 - <chủ đề ngắn>

- Exact question: <một câu hỏi, đọc một mình vẫn hiểu>
- Proposed/default: <câu trả lời đề xuất, nói thẳng kết quả>
- Required: Yes.
- Evidence: <vì sao phải hỏi, vì sao đề xuất như vậy>

| Status | Confirm | User response / note |
|---|---|---|
| Open | [ ] |  |
```

Người dùng trả lời bằng hai ô sau: `[x]` là đồng ý với đề xuất, có thể ghi thêm; `[ ]` kèm chữ là chọn cách khác. AI không sửa hai ô này.

## Khi người dùng hỏi lại

Dòng sau lệnh ghi mã câu (`DEC-02:`) và điều họ hỏi. Tìm câu trả lời trong Jira, hồ sơ và mã nguồn, rồi thêm vào cuối danh sách của đúng khối đó, trước bảng:

```markdown
- Follow-up: <câu người dùng hỏi>
- Answer: <trả lời, kèm bằng chứng>
```

Câu trả lời làm đổi đề xuất thì sửa `Proposed/default`. Không đụng bảng trả lời, không đổi trạng thái bước, không làm việc khác.

## Kết thúc

- Có câu hỏi: bước 2 là `Blocked`, ghi số câu đang chờ. Người dùng trả lời xong thì chạy bước 3.
- Không có câu hỏi: bước 2 là `Done`, ghi `Không có câu hỏi nghiệp vụ` và lý do trong một câu.
