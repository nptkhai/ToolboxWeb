# Bước 3 - Kế hoạch và phạm vi

Mục tiêu: kế hoạch đọc một màn hình là hiểu, phạm vi sửa chính xác, rồi dừng chờ duyệt.

## Lập kế hoạch

1. `Implementation Preview`: màn hình và bảng thay đổi. `Action` là `Will change`, `Conditional`, `Read-only` hoặc `No change`.
2. Điều cần người dùng quyết định ghi thành khối `DEC-xx`; ánh xạ dữ liệu ghi thành khối `MAP-xx`, theo khuôn trong `02-analysis-and-plan.md`. Chỉ hỏi điều ảnh hưởng tới cách làm. Mỗi khối có đề xuất và bằng chứng.
3. `Scope Lock` chỉ ghi khi mọi khối đã chốt: đúng tệp, hàm, đối tượng database. Viết kèm tên repo ở đầu. Không dùng `nếu cần`.
4. Tạo `04-test-cases.md`: `ID`, `AC`, `Priority`, `Executor` (`Agent` hoặc `User`), `Preparation/Data`, `Steps`, `Expected`, `Status`, `Evidence`.
5. Đổi database thì tạo `08-db_script_<MÃ>.sql`; không thì ghi `No DB change`.
6. Còn khối chưa chốt: Bước 3 là `Blocked`. Hết: `Ready for approval`.

## Bước 3 confirm

Trước khi đối chiếu, câu đã trả lời vẫn ghi `Open`. Xét hai ô `Confirm` và ghi chú, không xét cột `Status` cũ.

| Confirm | Ghi chú | Status |
|---|---|---|
| `[x]` | trống, hoặc bổ sung thêm | `Confirmed` |
| `[ ]` | câu trả lời thay cho đề xuất | `Confirmed` |
| `[ ]` | `Không áp dụng` kèm lý do | `Not applicable` |
| `[ ]` | trống | `Rejected`, còn vướng |

AI chỉ sửa `Status`, không sửa ô `Confirm` và ghi chú của người dùng. Ghi chú có chỗ mâu thuẫn hoặc không rõ thì chốt phần đã rõ và thêm một khối `DEC-xx` mới hỏi đúng chỗ đó. Mọi khối đã chốt thì cập nhật kế hoạch và `Scope Lock`, tính SHA-256 của mục `Decision Record`, ghi vào `Decision Record confirmation hash` ở cả `02` và `03`. `confirm` chưa cho phép sửa mã nguồn.
