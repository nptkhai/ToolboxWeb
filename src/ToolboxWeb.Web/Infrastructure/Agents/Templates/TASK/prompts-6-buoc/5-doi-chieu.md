# Bước 5 - Đối chiếu

Mục tiêu: kiểm tra như người chưa viết đoạn code này. Bước này không sửa mã nguồn.

1. Giao cho `qa`: đường dẫn hồ sơ và danh sách repo. **Không** kể lại `dev` đã làm gì hay vì sao.
2. `qa` xem thay đổi thật bằng `git status` và `git diff`, chạy test của `Agent`, và thử tìm trường hợp làm từng tiêu chí sai.
3. Chụp ảnh kết quả khi trang mở được bằng địa chỉ và không cần đăng nhập: lưu vào `attachments` của hồ sơ, tên `buoc-5-<AC>.png`. Không chụp được thì ghi lý do, không dựng ảnh thay thế. Người dùng có thể gửi ảnh của họ vào cùng thư mục: xem và đối chiếu.
4. PM ghi kết quả từ phiếu của `qa`:
   - `04-test-cases.md`, test `Agent`: `Passed` hoặc `Failed` kèm bằng chứng. Test `User` để nguyên.
   - `Commands And Verification`: lệnh và mã thoát thật. Lệnh không chạy được là `Not run`. Lỗi có sẵn từ trước thì ghi rõ và để phía trên; lệnh quyết định ghi ở dòng cuối cùng.
   - Mục `Verification` trong `03-execution-log.md`, mỗi tiêu chí một dòng: `AC-01: Đạt | Không đạt | Chưa kiểm được`, kèm bằng chứng.
   - Tệp đã đổi mà không có trong `Scope Lock`: ghi vào `Scope drift`. Phân biệt với thay đổi có sẵn của việc khác.

Kết thúc:

- Mọi tiêu chí `Đạt`, hoặc `Chưa kiểm được` nhưng đã có test `User`: bước 5 là `Done`. Liệt kê các test `User` còn lại: chuẩn bị gì, bấm gì, thấy gì là đạt. Người dùng ghi kết quả hoặc góp ý.
- Có tiêu chí `Không đạt` hoặc tệp ngoài phạm vi: bước 5 là `Blocked`, nêu lỗi và chỗ cần sửa. Người dùng quyết định chạy lại bước 4 hay bước 3.
