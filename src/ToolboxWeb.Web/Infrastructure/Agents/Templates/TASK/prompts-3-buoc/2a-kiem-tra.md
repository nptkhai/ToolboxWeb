# Bước 2a - Kiểm tra và đề xuất

Mục tiêu: nói được nguyên nhân kèm bằng chứng, rồi đề xuất một hướng xử lý. Chưa sửa mã nguồn.

Lệnh `bước 2a hỏi lại` thì chỉ làm mục "Khi người dùng hỏi lại" của `TASK\prompts-6-buoc\2-phan-tich.md`.

## 1. Tìm nguyên nhân

1. Giao cho `khao-sat` tìm luồng gây ra triệu chứng. Ghi `Affected Entry Point` và `Impact Evidence` trong `02-analysis-and-plan.md`.
2. Liệt kê các nguyên nhân có thể, mỗi nguyên nhân kèm cách kiểm chứng.
3. Mã nguồn đã đủ để kết luận: sang mục 3, ghi rõ vì sao không cần script.

## 2. Cần xem dữ liệu

1. Giao cho `du-lieu` viết `07-check_<MÃ>.sql`: chỉ đọc, đầu tệp ghi chạy ở database nào và gửi lại gì, mỗi câu lệnh có tiêu đề nói nó loại trừ nguyên nhân nào.
2. Bước 2a là `Blocked`, `Result` ghi `Chờ kết quả 07-check_<MÃ>.sql`. Dừng. AI không tự chạy script.
3. Người dùng đặt kết quả vào `attachments` rồi gọi lại bước 2a. Đọc mọi tệp mới ở đó, ghi điều rút ra vào `Check Results` của `03-execution-log.md`: tệp nào, thấy gì, loại trừ hay xác nhận nguyên nhân nào. Không chép dữ liệu cá nhân vào hồ sơ.
4. Vẫn chưa kết luận được: viết script tiếp theo `07-check_<MÃ>_2.sql`, rồi chờ như trên.

## 3. Đề xuất

- Ghi nguyên nhân đã xác nhận ở đầu `Technical Choices`, kèm bằng chứng.
- Còn điều chỉ người dùng biết thì hỏi bằng khối `DEC-xx` theo khuôn của `TASK\prompts-6-buoc\2-phan-tich.md`, bước 2a là `Blocked`.
- Nhận câu trả lời, ghi `Implementation Preview`, `Scope Lock`, script sửa dữ liệu và `04-test-cases.md` đúng theo mục 1 đến 4 của `TASK\prompts-6-buoc\3-chot-huong.md`. Luôn có ít nhất một test `User` tái hiện lại triệu chứng.
- Chỉ cần sửa dữ liệu, không sửa code: bước 2a là `Done`, bước 2b là `Skipped`, nói rõ người dùng tự chạy script nào rồi kiểm lại.

Kết thúc: còn lại thì bước 2a là `Ready for approval`. Báo nguyên nhân, hướng xử lý, số tệp sẽ sửa. Dừng: chỉ lệnh `bước 2b approve` mới cho phép sửa mã nguồn.
