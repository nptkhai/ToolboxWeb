# Bước 3 - Chốt nghiệp vụ và hướng làm

Mục tiêu: một bản tóm tắt để người dùng đọc vài phút là duyệt được: sửa màn nào, tệp nào, đổi gì. Chưa sửa mã nguồn.

## 1. Nhận câu trả lời

Lúc bước này bắt đầu, mọi khối `DEC-xx` đều ghi `Open`, kể cả câu người dùng đã trả lời: `Open` chỉ có nghĩa là AI chưa đối chiếu. Không xét cột `Status`. Đọc hai ô bên cạnh rồi tự ghi `Status` mới:

| `Confirm` | `User response / note` | Nghĩa là | `Status` mới |
|---|---|---|---|
| `[x]` | trống | Đã trả lời: theo đề xuất | `Confirmed` |
| `[x]` | có chữ | Đã trả lời: theo đề xuất, cộng thêm ghi chú | `Confirmed` |
| `[ ]` | có chữ | Đã trả lời: làm theo ghi chú, bỏ đề xuất | `Confirmed` |
| `[ ]` | `Không áp dụng: …` | Đã trả lời: bỏ câu này | `Not applicable` |
| `[ ]` | trống | Chưa trả lời | giữ `Open` |

Chỉ hàng cuối của bảng được giữ `Open`. Ghi chú có chỗ chưa đủ rõ để làm thì vẫn chốt câu đó theo phần đã rõ, rồi thêm một khối `DEC-xx` mới theo khuôn của `2-phan-tich.md`, hỏi đúng chỗ chưa rõ kèm đề xuất. Còn câu `Open`, cũ hay mới, thì bước 3 là `Blocked`, dừng tại đây. Hết thì đặt bước 2 là `Done`, ghi giờ vào `Last reconciled at`, và đưa nghiệp vụ đã chốt vào `Facts And Rules` cùng `Acceptance Criteria` của `01-requirement.md`, nguồn ghi mã `DEC-xx`.

Có dòng góp ý đi kèm lệnh thì đó là ý người dùng muốn đổi hướng: làm lại theo ý đó và ghi vào `Technical Choices`.

## 2. Chọn cách làm

- Chọn cách sửa nhỏ nhất đáp ứng các tiêu chí. Không tái cấu trúc, không thêm thư viện.
- Mỗi lựa chọn kỹ thuật đáng kể ghi một dòng ở `Technical Choices`: chọn gì, vì sao, đã bỏ cách nào.
- Chỉ thêm `DEC-xx` mới khi phải đổi cấu trúc bảng, đổi API mà nơi khác đang gọi, hoặc hai cách cho kết quả khác nhau với người dùng cuối. Khi đó bước 3 là `Blocked`.

## 3. Ghi phạm vi

- `Implementation Preview`: màn hình, rồi bảng từng thay đổi. `Action` là `Will change`, `Read-only` hoặc `No change`.
- `Scope Lock` → `Allowed Changes`: đúng các tệp sẽ sửa, viết `` `repo\đường\dẫn\Tệp.cs` ``, luôn có tên repo ở đầu. Tệp mới ghi ở `Allowed New Files`, cùng cách viết. Không dùng `nếu cần`, `có thể`, `*`.
- Đổi database: tạo `08-db_script_<MÃ>.sql` trong hồ sơ. Thủ tục và view ghi trọn định nghĩa `CREATE OR ALTER`. Không đổi thì ghi `No DB change`.

## 4. Ghi test

Tạo `04-test-cases.md` với bảng:

```markdown
| ID | AC | Priority | Executor | Preparation/Data | Steps | Expected | Status | Evidence |
|---|---|---|---|---|---|---|---|---|
| TC-01 | AC-01 | High | User | … | … | … | Not run |  |
```

- `Executor` là `Agent` nếu AI chạy được bằng lệnh, `User` nếu phải bấm trên màn hình.
- Test của `User`: 1 đến 5, chỉ luồng chính và chỗ dễ sai. **Luôn có ít nhất một**, kể cả khi AI tự chạy được hết: người dùng phải tự nhìn thấy kết quả một lần. Ghi rõ bấm gì, thấy gì là đạt.
- Mỗi tiêu chí có ít nhất một test.

## Kết thúc

Bước 3 là `Ready for approval`. Báo màn hình, số tệp sẽ sửa, rủi ro lớn nhất. Dừng: chỉ lệnh `bước 4 approve` mới cho phép sửa mã nguồn.
