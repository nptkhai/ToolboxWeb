# Bước 2 - Phân tích ảnh hưởng

Mục tiêu: chứng minh luồng chính và ranh giới ảnh hưởng, không quét cả repo.

1. Chỉ mở repo trong `Source scope`. `AUTO` thì suy ra repo từ yêu cầu và ghi lại.
2. Ghi `Affected Entry Point`: màn hình, mã màn hình hoặc route, lớp, hàm bắt đầu.
3. Đi một luồng chính từ giao diện tới dữ liệu, mỗi chặng ghi `tệp:dòng`.
4. Chỉ xem nhánh khác khi tiêu chí nhắc tới: vai trò, cấu hình, hàm dùng chung.
5. Tách `Confirmed Impact` và `Candidate Impact`. Nghi ngờ chưa phải là phạm vi được sửa.
6. Thiếu định nghĩa đối tượng database thì nêu tên và dừng, không đoán.
7. Bước 2 là `Done`.
