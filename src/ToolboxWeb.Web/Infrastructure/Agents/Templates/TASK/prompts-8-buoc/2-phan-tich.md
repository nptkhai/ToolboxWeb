# Bước 2 - Phân tích

Mục tiêu: chỉ ra đúng chỗ trong mã nguồn liên quan tới yêu cầu, có bằng chứng.

1. Đọc `01-requirement.md`. Chỉ mở các repo trong `Source scope`.
2. Tìm màn hình, form hoặc API bắt đầu luồng. Ghi vào `Affected Entry Point`: tên màn hình, mã màn hình hoặc route, lớp, hàm.
3. Đi một luồng chính từ đầu tới cuối: giao diện → xử lý → dữ liệu. Mỗi chặng ghi `tệp:dòng`.
4. Chỉ xem nhánh khác khi tiêu chí nghiệm thu nhắc tới: vai trò, cấu hình, đơn vị, chức năng dùng chung.
5. Ghi `Impact Evidence`:
   - `Confirmed Impact`: có bằng chứng.
   - `Candidate Impact`: nghi ngờ, chưa chứng minh. Đây chưa phải phạm vi được sửa.
   - `Regression Boundary`: chức năng khác dùng chung đoạn này.
6. Thiếu định nghĩa thủ tục, view hay bảng thì tìm trong nơi `AGENTS.md` chỉ định và trong hồ sơ. Vẫn thiếu thì ghi `Blocked` kèm tên đối tượng cần, không đoán.
7. Trả lời từng `UQ-xx` nếu có, kèm bằng chứng.

Ngừng tìm khi luồng chính và các nhánh trên đã rõ. Chưa đề xuất cách sửa ở bước này.
