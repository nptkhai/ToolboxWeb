# Bước 4 - Code

Mục tiêu: sửa đúng phạm vi đã duyệt và build được.

## Trước khi giao việc

Dừng, không sửa gì nếu:

- Lệnh không có `approve`.
- Bước 3 không phải `Ready for approval`, hoặc còn `DEC-xx` chưa `Confirmed` hay `Not applicable`.
- `Scope Lock` trống, hoặc có tệp nằm ngoài `Source scope`.
- Tệp trong phạm vi đang có thay đổi chưa commit mà không giữ nguyên được.

## Giao việc

1. Giao cho `dev`: đường dẫn hồ sơ, tiêu chí, `Scope Lock`, lệnh build hẹp nhất bao phủ phần sửa. Nhiều repo thì giao lần lượt theo thứ tự database, backend, frontend.
2. Có `08-db_script_<MÃ>.sql` cần viết hoặc sửa thì giao cho `du-lieu` trước.
3. Build lỗi thì `dev` sửa và chạy lại, tối đa 3 lần. Vẫn lỗi thì bước 4 là `Blocked` và dừng.
4. `dev` báo cần tệp ngoài phạm vi: ghi `Scope drift` trong `03-execution-log.md`, bước 4 là `Blocked`, dừng.

## Chạy lại sau khi có lỗi hoặc góp ý

Bước 4 được gọi lại khi bước 5 không đạt, người dùng test không đạt, hoặc người dùng góp ý (dòng sau lệnh). Đọc góp ý, các dòng `Failed` trong `03` và `04`, và ảnh mới trong `attachments`; chỉ sửa các điểm đó. Góp ý ghi nguyên văn vào `Timeline`. Sau khi sửa: đặt bước 5 và 6 về `Pending`, đặt các test `Failed` về `Not run`, giữ nguyên phần `Evidence` cũ.

## Ghi lại

- `Actual changed files`: từng tệp đã sửa, viết như trong `Scope Lock`.
- `Commands And Verification`: lệnh, mã thoát thật, `Passed` hoặc `Failed`. Không chạy được thì `Not run` kèm lý do. Lệnh quyết định đạt hay không ghi ở dòng cuối cùng của bảng.
- Cột `Result` của bước 4: tóm tắt đã sửa gì, một đến hai câu, viết cho người không đọc code.
- Bước 4 là `Done` khi build đạt. Không tự nhận xét là đúng yêu cầu: đó là việc của bước 5. Không commit.
