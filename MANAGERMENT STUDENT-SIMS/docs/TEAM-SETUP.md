# Hướng dẫn cho thành viên nhóm (pull về chạy được ngay)

## 1. Lấy bản mới nhất từ GitHub

Visual Studio: **Git → Pull**. Hoặc trong PowerShell, tại thư mục solution:

```powershell
git pull origin master
```

**Nếu pull báo lỗi** kiểu *"Your local changes … would be overwritten by merge"*: lúc chạy web, máy bạn đã ghi vào các file
`App_Data/*.csv`, nên git không cho ghi đè. Khi đó bạn **không thấy các file mới sửa/xoá** vì pull chưa chạy. Chọn một cách:

- Lấy đúng bản trên GitHub (bỏ dữ liệu thử trên máy mình):
  ```powershell
  git fetch origin
  git reset --hard origin/master
  ```
- Muốn giữ thay đổi của mình rồi mới pull:
  ```powershell
  git stash
  git pull origin master
  git stash pop
  ```

Pull xong, kiểm tra: `git log --oneline -1` phải giống commit mới nhất trên trang GitHub.

## 2. Chạy web

Nhấn **F5**. Web tự tạo database `SimsDb` trên LocalDB và tự nạp dữ liệu dùng chung (tài khoản, phân quyền, học phí)
từ `Database/SimsDb.sql`. Ảnh đại diện và file bài nộp nằm sẵn trong `App_Data/avatars`, `App_Data/uploads`.

Nếu web dừng với thông báo *"SQL Server LocalDB could not be reached"*:

```powershell
SqlLocalDB start MSSQLLocalDB
```

(nếu vẫn lỗi: `SqlLocalDB stop MSSQLLocalDB` rồi `SqlLocalDB start MSSQLLocalDB`), sau đó F5 lại.

## 3. Đăng nhập bằng Google

Khoá Google là **bí mật nên không có trong repo**. Xin trưởng nhóm `ClientId` và `ClientSecret` (nhắn riêng), rồi chạy
trong thư mục project `MANAGERMENT STUDENT-SIMS`:

```powershell
powershell -ExecutionPolicy Bypass -File ".\Setup-GoogleLogin.ps1"
```

Nhập 2 giá trị khi được hỏi, rồi F5 lại. Ngoài ra:

- Trưởng nhóm phải thêm Gmail của bạn vào **Test users** trong Google Cloud Console (OAuth consent screen) khi app
  đang ở chế độ Testing; redirect URI là `https://localhost:7100/signin-google`.
- Gmail đó phải **trùng email** của một tài khoản SIMS đang hoạt động (Admin sửa ở trang Users).

## 4. Sinh viên không đăng ký được học phần

Sinh viên chỉ đăng ký được khi **đợt đăng ký của học kỳ đang Open và còn trong thời gian**. Admin vào
**Course Registration Management → Edit registration period**: chọn trạng thái **Open**, đặt ngày kết thúc sau hôm nay,
bấm Save. Lớp học phần phải ở trạng thái mở đăng ký (Admin mở lớp ở cùng trang).

## 5. Database chung cho cả nhóm (SQL Server online)

Mặc định mỗi máy có LocalDB riêng nên dữ liệu SQL (tài khoản, học phí, phân quyền, nhật ký) **không tự đồng bộ**.
Dùng một database online chung thì ai sửa, người khác thấy ngay.

### 5.1 Trưởng nhóm tạo database (làm 1 lần) – Azure SQL miễn phí

1. Vào <https://portal.azure.com> (sinh viên dùng gói **Azure for Students**, không cần thẻ).
2. **Create a resource → SQL Database**:
   - *Database name*: `SimsDb`
   - *Server*: **Create new** → đặt tên (ví dụ `sims-team`), vùng *Southeast Asia*,
     *Authentication*: **Use SQL authentication**, đặt *Server admin login* và *Password* (giữ kín).
   - *Compute + storage*: bấm **Apply offer** (Free offer) nếu có, hoặc chọn *Basic*.
3. Tab **Networking**: *Connectivity method* = **Public endpoint**; bật **Add current client IP address**.
4. **Review + create**.
5. Sau khi tạo xong: SQL server → **Networking → Firewall rules**: thêm IP của từng thành viên
   (mỗi người xem IP ở <https://whatismyip.com>). Cách nhanh nhưng kém an toàn hơn: một rule `0.0.0.0` – `255.255.255.255`.
6. Gửi **riêng** cho từng thành viên: tên server (`sims-team.database.windows.net`), database `SimsDb`,
   user và mật khẩu.

### 5.2 Chuyển dữ liệu hiện có lên (trưởng nhóm, làm 1 lần)

Trong thư mục project `MANAGERMENT STUDENT-SIMS`:

```powershell
powershell -ExecutionPolicy Bypass -File ".\Setup-SharedDatabase.ps1"
```

Nhập server, database, user, mật khẩu → nhấn **F5** một lần (web tự tạo bảng trong database online) → tắt web, rồi:

```powershell
powershell -ExecutionPolicy Bypass -File ".\Database\Copy-LocalToShared.ps1"
```

Script chép toàn bộ tài khoản, phân quyền, học phí, khoản phí, nhật ký từ LocalDB của máy bạn lên database chung
(chạy lại không chép trùng; LocalDB không bị sửa).

### 5.3 Mỗi thành viên (làm 1 lần)

```powershell
powershell -ExecutionPolicy Bypass -File ".\Setup-SharedDatabase.ps1"
```

Nhập thông tin trưởng nhóm gửi → **F5**. Thông tin kết nối được lưu bằng `dotnet user-secrets` trên máy bạn,
**không nằm trong repo**. Muốn quay lại LocalDB: thêm `-UseLocal` vào lệnh trên.

Nếu web báo *"could not be reached"*: kiểm tra mạng và nhờ trưởng nhóm thêm IP của bạn vào firewall (bước 5.1.5).

Lưu ý: dữ liệu học vụ (sinh viên, lớp, điểm, điểm danh, bài tập) vẫn ở `App_Data/*.csv` và đồng bộ qua **git pull/push**.

### Không dùng database online?

Có thể chụp dữ liệu SQL vào repo: `.\Database\Export-Snapshot.ps1` → commit + push `Database/SimsDb.sql` → máy khác
pull + F5. Chi tiết: `docs/DATABASE.md`.
