# Bước 1 - Tiếp nhận

Mục tiêu: ghi đúng yêu cầu và tiêu chí nghiệm thu. Chưa đọc mã nguồn.

1. Chưa có thư mục hồ sơ thì tạo, chép 3 tệp trong `TASK\prompts-8-buoc\mau` vào và thay `{{KEY}}` bằng mã issue. Đã có thì dùng tiếp, không ghi đè nội dung.
2. Đọc issue trên Jira theo cách ghi trong `AGENTS.md`. Không có hướng dẫn thì gọi `GET rest/api/2/issue/<MÃ>` với biến môi trường `JIRA_BASE_URL` và `JIRA_TOKEN` (`Authorization: Bearer`). Lấy tiêu đề, mô tả, bình luận, danh sách tệp đính kèm. Không lưu JSON thô.
3. Chỉ tải tệp đính kèm ảnh hưởng tới yêu cầu. Chuyển đổi trong thư mục tạm; chỉ giữ tệp cần làm bằng chứng, trong `attachments` của hồ sơ.
4. Ghi `01-requirement.md`:
   - Mục tiêu, trong phạm vi, ngoài phạm vi.
   - Mỗi ý ghi `Confirmed` (Jira hoặc người dùng nói rõ), `Inferred` (AI suy ra) hoặc `Open` (thiếu, mâu thuẫn), kèm nguồn.
   - Tiêu chí nghiệm thu `AC-01`, `AC-02`…: mỗi tiêu chí là một kết quả nhìn thấy hoặc đo được.
   - Câu hỏi bổ sung của người dùng, nếu có, ghi nguyên văn thành `UQ-01`, `UQ-02`… ở mục `User Questions`.
5. Chọn repo:
   - Lệnh có `repo` thì dùng đúng các repo đó.
   - Không có thì đề xuất từ mô tả Jira và tài liệu thành phần hệ thống (nếu `AGENTS.md` chỉ tới), rồi hỏi người dùng bằng công cụ hỏi. Chưa chốt thì ghi bước 1 là `Blocked` và dừng.
   - Ghi repo đã chốt vào `Source scope` ở cả `01` và `03`. Từ bước 2, chỉ mở các repo này.

Dừng khi: không đọc được Jira và không có nguồn khác; hoặc các nguồn mâu thuẫn về kết quả mong muốn. Ghi rõ thiếu gì.
