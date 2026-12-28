# Bước 3 - Nghiệp vụ

Mục tiêu: hỏi người dùng đúng những gì chỉ họ biết. Ít câu, mỗi câu trả lời được ngay.

## Câu nào được hỏi

Chỉ hỏi khi đủ cả hai:

1. Câu trả lời làm đổi điều người dùng cuối nhìn thấy, dữ liệu được lưu, hoặc phạm vi công việc.
2. Không tìm được trong Jira, tài liệu, hồ sơ hay mã nguồn.

Không hỏi về đặt tên, cấu trúc code, thư viện, cách tổ chức hàm: AI tự chọn ở bước 4 và ghi lý do. Không hỏi lại điều Jira đã nói. Nếu có hơn 5 câu, xem lại từng câu theo hai điều kiện trên và gộp các câu cùng một ý.

## Cách ghi

Mỗi câu một khối trong `02-analysis-and-plan.md`, mục `Decision Record` → `Decision Questions`, đúng khuôn này:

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

## Kết thúc

- Có câu hỏi: bước 3 là `Blocked`, ghi số câu đang chờ, dừng. Người dùng trả lời xong thì chạy bước 4.
- Không có câu hỏi: bước 3 là `Done`, ghi `Không có câu hỏi nghiệp vụ` và lý do trong một câu.
