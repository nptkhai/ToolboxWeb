# Quy trình 3 bước

Dùng để kiểm tra và sửa lỗi: tìm nguyên nhân bằng dữ liệu trước, sửa sau.

## Cách gọi

```text
Làm theo TASK\prompts-3-buoc: <MÃ ISSUE>, repo <repo>, bước <bước>
```

- `bước`: `1`, `2a`, `2b approve` hoặc `3`. `2a hỏi lại` là người dùng hỏi thêm về một câu hỏi.
- Các dòng sau dòng lệnh là lời của người dùng cho đúng bước đó. Không có thì không hỏi lại.

```text
Làm theo TASK\prompts-3-buoc: ABC-101, repo app, bước 1
Làm theo TASK\prompts-3-buoc: ABC-101, repo app, bước 2a
Làm theo TASK\prompts-3-buoc: ABC-101, repo app, bước 2b approve
```

Các mục **Vai**, **Hồ sơ của issue** và **Quy tắc chung** trong `TASK\prompts-6-buoc\README.md` áp dụng nguyên vẹn, kể cả việc phần Docs-as-State trong `AGENTS.md` không áp dụng. Đọc các mục đó trước. Chỉ khác:

- Nhật ký có dòng `- Workflow: 3-step`, mẫu ở `TASK\prompts-3-buoc\mau`.
- `Ready for approval` dùng cho bước 2a.
- Chỉ `2b approve` được sửa mã nguồn.

## Các bước

| Bước | Tệp | Vai | Xong khi | Dừng chờ người dùng |
|---|---|---|---|---|
| 1 Tiếp nhận | `1-tiep-nhan.md` | PM | Có triệu chứng, cách tái hiện, tiêu chí | Khi yêu cầu mơ hồ hoặc chưa rõ repo |
| 2a Kiểm tra và đề xuất | `2a-kiem-tra.md` | khao-sat, du-lieu | Có nguyên nhân kèm bằng chứng và hướng xử lý | Chờ kết quả script, rồi luôn chờ duyệt |
| 2b Xử lý | `2b-xu-ly.md` | dev, du-lieu | Đã sửa và build được | Luôn, người dùng kiểm lại |
| 3 Bàn giao | `3-ban-giao.md` | PM | Có nội dung commit và MR | Luôn, người dùng tự commit |

Người dùng kiểm lại mà chưa đạt: gọi lại `2b approve` nếu hướng đúng, `2a` nếu nguyên nhân sai.
