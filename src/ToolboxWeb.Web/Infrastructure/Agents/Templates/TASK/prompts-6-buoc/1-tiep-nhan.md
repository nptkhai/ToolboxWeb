# Bước 1 - Tiếp nhận

Mục tiêu: ghi đúng yêu cầu và tiêu chí nghiệm thu. Chưa đọc mã nguồn, chưa xét nghiệp vụ.

1. Hồ sơ thường đã được tạo sẵn theo mẫu. Chưa có thì chép 3 tệp trong `TASK\prompts-6-buoc\mau` vào và thay `{{KEY}}` bằng mã issue, `{{REPOS}}` bằng repo trong lệnh hoặc `AUTO`. Đã có nội dung thì bổ sung, không ghi đè.
2. Đọc issue trên Jira theo cách ghi trong `AGENTS.md`. Không có hướng dẫn thì gọi `GET rest/api/2/issue/<MÃ>` với biến môi trường `JIRA_BASE_URL` và `JIRA_TOKEN` (`Authorization: Bearer`). Lấy tiêu đề, mô tả, bình luận, danh sách tệp đính kèm và subtask. Không lưu JSON thô.
3. Chỉ tải tệp đính kèm ảnh hưởng tới yêu cầu. Chuyển đổi trong thư mục tạm; chỉ giữ tệp cần làm bằng chứng, trong `attachments` của hồ sơ.
4. Xét độ rõ của yêu cầu theo bảng dưới. Có ý nào rơi vào bảng thì hỏi trước khi ghi tiếp.
5. Ghi `01-requirement.md`:
   - Mục tiêu, trong phạm vi, ngoài phạm vi.
   - Mỗi ý ghi `Confirmed` (Jira hoặc người dùng nói rõ), `Inferred` (AI suy ra) hoặc `Open` (thiếu, mâu thuẫn), kèm nguồn.
   - Tiêu chí nghiệm thu `AC-01`, `AC-02`…: mỗi tiêu chí là một kết quả nhìn thấy hoặc đo được.
   - Lời nhắn của người dùng, nếu có, ghi nguyên văn thành `UQ-01`, `UQ-02`… ở mục `User Questions`.
6. Chọn repo:
   - Lệnh có `repo` thì dùng đúng các repo đó.
   - Không có thì đề xuất từ mô tả Jira và tài liệu thành phần hệ thống (nếu `AGENTS.md` chỉ tới), rồi hỏi người dùng.
   - Ghi repo đã chốt vào `Source scope` ở cả `01` và `03`. Từ bước 2, chỉ mở các repo này.

## Yêu cầu mơ hồ là gì

| Mã | Dấu hiệu |
|---|---|
| M1 | Không biết màn hình hay chức năng nào |
| M2 | Không biết hiện tại ra sao, hoặc báo lỗi mà không có cách tái hiện |
| M3 | Không biết kết quả mong muốn là gì |
| M4 | Mô tả, bình luận và ảnh mâu thuẫn nhau |
| M5 | Dựa vào tệp hay liên kết không mở được |
| M6 | Gộp nhiều việc không liên quan |

- Hỏi bằng công cụ hỏi, mỗi ý một câu, tối đa 4 câu, bắt đầu bằng mã: `[M1] …`. Nêu đã đọc gì mà vẫn chưa rõ.
- Mỗi câu có 1 đến 3 cách hiểu hợp lý nhất, và luôn có lựa chọn `Bỏ qua, AI tự hiểu`. Không nghĩ ra cách hiểu nào thì lựa chọn còn lại là `Dừng, để tôi bổ sung Jira`. Không thêm lựa chọn kiểu "tôi sẽ gõ": người dùng luôn gõ được câu khác.
- Người dùng bỏ qua thì chọn cách hiểu hợp lý nhất, ghi vào `Facts And Rules` là `Inferred` kèm chữ `người dùng cho bỏ qua`, rồi đi tiếp.
- Cách tính, quy tắc, ngoại lệ là **nghiệp vụ**: để dành cho bước 2, không hỏi ở đây.
- Đủ rõ thì không hỏi. Không hỏi cho có.

Kết thúc: bước 1 là `Done`. Là `Blocked` khi không đọc được Jira và không có nguồn khác, chưa chốt được repo, hoặc người dùng chọn dừng để bổ sung Jira; ghi rõ thiếu gì.
