# Bước 6 - Đối chiếu

Mục tiêu: kiểm tra như người chưa viết đoạn code này. Chạy ở phiên khác với bước 5; lượt do Toolkit chạy luôn là phiên mới. Bước này không sửa mã nguồn.

1. Đọc tiêu chí ở `01`, phạm vi ở `02`, rồi xem thay đổi thật bằng `git status` và `git diff` ở từng repo. Không dựa vào phần tự nhận xét trong nhật ký.
2. Tệp đã đổi mà không có trong `Scope Lock`: ghi vào `Scope drift`. Phân biệt với thay đổi có sẵn của việc khác.
3. Với từng `AC-xx`: chỉ ra đoạn code đáp ứng, chạy test `Agent` tương ứng, thử tìm trường hợp làm nó sai (giá trị trống, biên, vai trò khác, dữ liệu cũ).
4. Ghi vào `04-test-cases.md` cho test `Agent`: `Passed` hoặc `Failed` kèm bằng chứng. Test `User` để nguyên.
5. Ghi lệnh và mã thoát thật vào `Commands And Verification`. Lệnh không chạy được là `Not run`, không phải `Passed`. Lỗi có sẵn từ trước thì ghi rõ và để phía trên; lệnh quyết định ghi ở dòng cuối cùng.
6. Thêm mục `Verification` trong `03-execution-log.md`, mỗi tiêu chí một dòng: `AC-01: Đạt | Không đạt | Chưa kiểm được`, kèm bằng chứng.

Kết thúc:

- Mọi tiêu chí `Đạt`, hoặc `Chưa kiểm được` nhưng đã có test `User`: bước 6 là `Done`.
- Có tiêu chí `Không đạt` hoặc tệp ngoài phạm vi: bước 6 là `Blocked`, nêu lỗi và chỗ cần sửa. Người dùng quyết định chạy lại bước 5 hay bước 4.
