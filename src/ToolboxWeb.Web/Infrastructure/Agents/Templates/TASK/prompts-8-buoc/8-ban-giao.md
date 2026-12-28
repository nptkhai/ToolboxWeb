# Bước 8 - Bàn giao

Mục tiêu: soạn sẵn mọi thứ để người dùng tự commit và tạo merge request.

1. Kiểm tra: bước 6 là `Done`, mọi test `User` đã `Passed` hoặc được người dùng bỏ qua. Chưa đủ thì nêu phần thiếu và dừng.
2. Tạo `05-handover.md` với các mục:
   - `Summary`: đã đổi gì, viết cho người không đọc code.
   - `AC Coverage`: từng tiêu chí và bằng chứng.
   - `Changed Files`: chia theo repo, theo thứ tự nên commit: database, backend, frontend.
   - `Commit And Merge Request`: với mỗi repo, một nội dung commit có mã issue ở đầu, tiêu đề và mô tả merge request.
   - `DB And Rollback`: script cần chạy, chạy trước hay sau khi triển khai, cách quay lại.
   - `Residual Risks`: chỗ chưa kiểm được.
   - `Candidate Lessons`: điều nên thêm vào tài liệu chung, để người dùng quyết định.
3. Bước 7 là `Done` hoặc `Skipped`, bước 8 là `Done`.

Không commit, không push, không tạo merge request, không đổi trạng thái Jira.
