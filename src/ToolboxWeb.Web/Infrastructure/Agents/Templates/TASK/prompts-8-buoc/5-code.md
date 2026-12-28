# Bước 5 - Code

Mục tiêu: sửa đúng phạm vi đã duyệt và build được.

## Trước khi sửa

Dừng, không sửa gì nếu:

- Lệnh không có `approve`.
- Bước 4 không phải `Ready for approval`, hoặc còn `DEC-xx` chưa `Confirmed` hay `Not applicable`.
- `Scope Lock` trống, hoặc có tệp nằm ngoài `Source scope`.
- Tệp trong phạm vi đang có thay đổi chưa commit mà không giữ nguyên được.

## Sửa

1. Chỉ sửa tệp trong `Scope Lock`. Cần thêm tệp khác thì dừng, ghi `Scope drift` trong `03-execution-log.md` và báo.
2. Giữ mã hóa, BOM và kiểu xuống dòng của từng tệp. Theo cách viết của code xung quanh.
3. Không đổi hành vi của vai trò, cấu hình, đơn vị khác nếu tiêu chí không yêu cầu.
4. Chạy lệnh build hẹp nhất bao phủ phần đã sửa. Lỗi thì sửa và chạy lại, tối đa 3 lần. Vẫn lỗi thì bước 5 là `Blocked` và dừng.

## Chạy lại sau khi có lỗi

Bước 5 được gọi lại khi bước 6 không đạt hoặc người dùng test không đạt. Đọc các dòng `Failed` trong `03-execution-log.md` và `04-test-cases.md`, chỉ sửa các lỗi đó. Sau khi sửa: đặt bước 6 về `Pending`, đặt các test `Failed` về `Not run` và giữ nguyên phần `Evidence` cũ.

## Ghi lại

- `Actual changed files`: từng tệp đã sửa, viết như trong `Scope Lock`.
- `Commands And Verification`: lệnh, mã thoát thật, `Passed` hoặc `Failed`. Không chạy được thì `Not run` kèm lý do. Lệnh quyết định đạt hay không ghi ở dòng cuối cùng của bảng.
- Bước 5 là `Done` khi build đạt. Không tự nhận xét là đúng yêu cầu: đó là việc của bước 6. Không commit.
