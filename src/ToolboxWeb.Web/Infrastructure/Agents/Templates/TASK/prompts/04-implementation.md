# Bước 4 - Viết code

Chỉ chạy khi lệnh có `approve`, Bước 3 là `Ready for approval`, mọi khối `DEC`/`MAP` đã chốt và mã băm khớp. Không đủ thì dừng, yêu cầu chạy `Bước 3 confirm`.

1. Nêu lại repo và các tệp trong `Scope Lock`. Kiểm tra thay đổi chưa commit ở các tệp đó và giữ nguyên chúng.
2. Sửa ít nhất có thể để đạt tiêu chí. Không thêm thư viện, không tái cấu trúc.
3. Cần tệp ngoài `Scope Lock` thì dừng và ghi `Scope drift`.
4. Chạy lệnh build hẹp nhất bao phủ phần đã sửa.
5. Ghi `Actual changed files`, lệnh, mã thoát và `Passed`, `Failed` hoặc `Not run` kèm lý do.
6. Bước 4 là `Done`. Dừng trước Bước 5.
