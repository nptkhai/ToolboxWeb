# Sao lưu và đồng bộ giữa site IIS và bản desktop

Quyết định của chủ dự án ngày 25/12/2026: gộp hai chiều, bấm tay kèm tự động tùy chọn, sao lưu theo từng người và cho toàn hệ thống. Trang trong app: **Sao lưu & đồng bộ** (`/backup-sync.html`, menu tài khoản và Ctrl+K), có ở chế độ Server và Desktop; chế độ Web không có dữ liệu nên không có trang này.

## Cách dùng

### Ghép một máy tính
1. Trên site IIS (mở bằng trình duyệt, đăng nhập): Sao lưu & đồng bộ > **Ghép máy tính**, sao chép mã. Mã chỉ hiện một lần và hết hạn sau 15 phút nếu chưa dùng.
2. Trên bản desktop: Sao lưu & đồng bộ, dán mã, **Ghép với máy chủ**. Ghép xong chưa có gì thay đổi.
3. Bấm **Đồng bộ**. Lần đầu luôn hiện bản xem trước; bấm **Đồng bộ ngay** để làm thật.

Địa chỉ trong mã là địa chỉ đang mở trang ở bước 1:
- IIS và desktop trên cùng một máy: mở site bằng `http://localhost:<cổng>`, không dùng tên máy hay IP.
- Hai máy khác nhau: site phải có HTTPS. `Sync:AllowHttp=true` chỉ dành cho site đứng sau proxy đã lo HTTPS; khi đó mật khẩu trong ghi chú không được gửi.

Mở site IIS bằng trình duyệt thường, không mở trong cùng hồ sơ trình duyệt với bản desktop: hai địa chỉ `localhost` khác cổng dùng chung cookie nên sẽ đăng xuất lẫn nhau. Cửa sổ của bản desktop đã cài có hồ sơ riêng nên không bị.

### Đồng bộ
- **Đồng bộ** (hai chiều), **Chỉ lấy về**, **Chỉ đẩy lên**, **Xem trước**.
- **Tự đồng bộ** mỗi 5/15/30/60 phút khi Toolkit đang mở; mặc định tắt.
- **Đẩy từ site IIS:** nút "Đẩy sang máy này" hoặc "Đồng bộ hai chiều" để lại yêu cầu. Desktop chỉ nghe `127.0.0.1` nên site không gọi vào được; desktop tự hỏi mỗi phút.
- Khi dữ liệu trên desktop vừa đổi do đồng bộ, màn hình đang mở hiện thanh mời tải lại.

### Bản sao lưu của từng người
- Tạo, tải về, xóa, khôi phục trên cả hai bên; trên site còn gửi được sang máy đã ghép. Desktop xem và khôi phục được bản sao nằm trên site.
- Khôi phục có hai kiểu: **Chỉ thêm mục còn thiếu** và **Thay bằng bản sao**. Dữ liệu đang có luôn được sao lưu trước.
- Bản sao gửi sang desktop chỉ hiện để xem, không tự ghi đè.
- Sau "Thay bằng bản sao", lần đồng bộ kế tiếp phải xem trước, vì trạng thái đó sẽ sang cả bên kia.
- Giữ 10 bản tự tạo và 10 bản tự động (trước lần đầu, trước khi khôi phục, tối đa một bản mỗi ngày khi đồng bộ có thay đổi).
- File tải về không có mật khẩu.

### Bản sao toàn hệ thống (chỉ site IIS)
File `backups/system/toolkit-server-<giờ UTC>.zip` cạnh database: `app.db`, `uploads/`, `keys/`. Không trang nào liệt kê hay cho tải, vì nó có dữ liệu mọi người **và** khóa giải mã mật khẩu.

| Cấu hình | Mặc định | Ý nghĩa |
|---|---|---|
| `Backup:EveryHours` | 24 (Development: 0) | Bản mới nhất cũ hơn chừng này thì tạo bản mới; 0 là tắt |
| `Backup:Keep` | 14 | Số bản giữ lại |
| `Backup:Path` | trống | Thư mục khác, ví dụ ổ đĩa khác; app pool cần quyền Modify |
| `Sync:Enabled` | `true` | Tắt đồng bộ trên site |
| `Sync:AllowHttp` | `false` | Xem phần ghép máy |

- App kiểm tra một phút sau khi khởi động rồi mỗi 30 phút. App pool ngủ thì không có gì chạy; lần thức dậy kế tiếp sẽ tạo bù.
- Mỗi bản được kiểm tra (`PRAGMA quick_check`) trước khi thay bản cũ. Kết quả ghi vào log.
- Giới hạn quyền NTFS của thư mục `backups`, và chép thêm một bản ra ổ hoặc máy khác.

**Khôi phục:** dừng site **và** app pool, rồi chạy bằng quyền quản trị:

```powershell
tools\backup\restore-server.ps1 -Backup <file zip> -DataFolder D:\WEBSITE\TOOLBOX_DATA
```

Script không chạy khi database đang mở, và chuyển dữ liệu cũ sang `before-restore-<giờ>` chứ không xóa. Các máy đã ghép tự nhận ra database vừa lùi về bản cũ: lần đồng bộ sau được xem trước, mục thiếu trên site được đẩy lên lại, không máy nào bị xóa dữ liệu.

## Đồng bộ những gì

| Loại | Ghi chú |
|---|---|
| Ghi chú và ghi chú con | Mật khẩu ghi chú Máy chủ: giải mã ở bên gửi, mã hóa lại bằng khóa của bên nhận; chỉ đi qua HTTPS hoặc trong cùng một máy |
| Việc cần làm, phiên tập trung, liên kết nhanh, prompt | Xóa việc từ bên kia vẫn là xóa mềm, "Hoàn tác" vẫn dùng được. Số lần dùng lấy số lớn hơn |
| Ảnh đại diện | |
| Lựa chọn Danh mục Jira | Không gồm dữ liệu đọc từ Jira |
| Quy tắc dùng AI | Chỉ dự án bị chặn, giới hạn mỗi ngày, số yêu cầu cùng lúc, tự gửi của trợ lý. Hai bên cùng sửa thì gộp danh sách dự án bị chặn |
| Nhật ký hoạt động | 90 ngày gần nhất, chỉ cộng dồn; không gồm dòng của chính việc sao lưu và đồng bộ |

Không đồng bộ: kết nối AI và khóa API, thư mục của Tệp & Thư mục, kết nối Jira, dòng mẫu Tabulator, dữ liệu chỉ nằm trong trình duyệt.

## Cách hoạt động

Desktop so ba phía: ở đây, trên site, và cả hai sau lần đồng bộ trước (`SyncBaseItems`). `SyncPlanner` là hàm thuần, mỗi dòng dưới đây có test.

| Ở đây | Trên site | Kết quả |
|---|---|---|
| đổi hoặc mới | không đổi hoặc chưa có | đẩy lên (và ngược lại là lấy về) |
| đã xóa | không đổi | xóa trên site (và ngược lại) |
| đã xóa | đã sửa | giữ bản đã sửa |
| đổi | đổi | bản mới hơn thắng, bản kia vào "Bản bị thay" 90 ngày |

- `SyncId` là tên của một mục ở mọi bản; `Id` chỉ có nghĩa trong một database. Mục chưa từng đồng bộ được ghép theo tiêu đề và giờ tạo, địa chỉ, hoặc tên prompt, nên prompt mẫu ở hai bên không bị nhân đôi.
- `ChangedAtUtc` do `ApplicationDbContext` tự ghi. Chênh lệch đồng hồ hai máy được bù khi so "mới hơn".
- Nhóm ghi chú không bị xóa khi còn ghi chú con được giữ lại.
- Mỗi mục ghi sang bên kia kèm dấu của bản đã thấy; mục vừa đổi trong lúc đó bị từ chối và để lần sau.
- Xóa hơn 20 mục, hoặc từ 4 mục trở lên và hơn một phần tư một loại: dừng lại chờ xem.
- `SyncDevice.Counter` tăng sau mỗi lần xong và desktop nhớ lại số đó. Site báo số nhỏ hơn nghĩa là database của site là bản cũ: bỏ dấu cũ, gộp như lần đầu.
- Đứt giữa chừng thì lần sau làm tiếp: phía desktop ghi trong một transaction, phía site nhớ theo từng phần đã gửi.
- Form ghi chú và prompt mở từ trước khi đồng bộ vẫn lưu được; bản bị ghi đè vào "Bản bị thay" (`FormVersion`).

### API trên site (`/api/sync`, `SyncApiController`)
- Chỉ có ở chế độ Server; nơi khác trả 404. Đăng nhập bằng `Authorization: Bearer <mã>`, không đọc cookie. Header `X-Toolkit-Sync` là số giao thức (`SyncProtocol.Version`), `X-Toolkit-Device` là id của máy.
- Mã 32 byte ngẫu nhiên; site chỉ lưu SHA-256, desktop lưu mã hóa trong `device.json`. Máy dùng mã đầu tiên giữ mã đó, máy khác bị từ chối. Gỡ máy có hiệu lực ngay.
- Tối đa 240 lần gọi mỗi phút từ một địa chỉ.
- Dấu của nội dung là HMAC với khóa suy ra từ mã, vì nội dung có thể gồm mật khẩu.
- Đổi nội dung của `SyncItem` là đổi dấu ở cả hai bên: tăng `SyncProtocol.Version`, và cập nhật cả site lẫn desktop.

### File
- `Services/Sync/`: `SyncRecords` (định dạng, dấu), `SyncRecordStore` (đọc và ghi từng loại, dùng cho cả đồng bộ, sao lưu và file xuất), `SyncPlanner`, `SyncClientService` và `SyncBackgroundService` (desktop), `SyncServerService` và `SyncDeviceService` (site), `SyncConflictService` ("Bản bị thay").
- `Services/Backup/`: `UserBackupService`, `DataRestoreService`, `SystemBackupService`.
- `Infrastructure/Sync/`: đăng nhập của máy đã ghép, client HTTP.
- Test: `SyncPlannerTests`, `SyncTests`, `SyncSignInTests`, `BackupTests` trong `tests/ToolboxWeb.Tests`.

### Thêm một loại dữ liệu mới
1. Entity có `ISyncItem` (chỉ mục duy nhất `UserId, SyncId`) nếu người dùng tạo và xóa từng mục.
2. Thêm loại vào `SyncKinds` và chữ `Sync.Kind.*`, nội dung vào `SyncItem` và `SyncHasher`, phần đọc và ghi vào `SyncRecordStore`.
3. Tăng `SyncProtocol.Version`.
4. Thêm vào `Everything_travels_both_ways` trong `SyncTests`.
