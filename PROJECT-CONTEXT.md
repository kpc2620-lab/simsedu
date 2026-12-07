# SIMS – Bối cảnh dự án và những gì đã làm

> Đọc file này **trước khi sửa hoặc xóa bất cứ thứ gì** trong dự án. Mục 4 liệt kê những thứ tuyệt đối không được xóa.
> Cập nhật lần cuối: 24/11/2026 · Commit mới nhất trên GitHub: `a6ea47f`.

---

## 1. Dự án là gì

**SIMS – Student Information Management System** của "Solaris University": web quản lý sinh viên viết bằng
**ASP.NET Core MVC (.NET 10)**, giao diện tiếng Anh, có **REST API**.

- Repo GitHub: `https://github.com/kpc2620-lab/quanlysinhvien` (nhánh `master`). ⚠️ Repo đang **Public**.
- Chạy: mở `MANAGERMENT STUDENT-SIMS.slnx` bằng Visual Studio, chọn startup project **MANAGERMENT STUDENT-SIMS**, nhấn **F5**
  → `https://localhost:7100`.

### 3 vai trò

| Vai trò | Làm được gì |
|---|---|
| **Admin** (phòng đào tạo) | Quản lý sinh viên, giảng viên, môn học, ngành, học kỳ, lớp học phần, đợt đăng ký, xếp lịch, học phí, tài khoản, ma trận phân quyền, nhật ký hệ thống, báo cáo |
| **Teacher** (giảng viên; trong dữ liệu cũ có thể ghi là "Faculty") | Lớp mình dạy, lịch dạy, điểm danh (có mã điểm danh), nhập/khóa điểm, tài liệu, bài tập, chấm bài |
| **Student** | Đăng ký học phần, thời khóa biểu, kết quả/GPA, bảng điểm, điểm danh bằng mã, nộp bài, học phí |

Quyền chi tiết theo **Ma trận phân quyền** (Admin → Permission Matrix). Tắt một quyền là trang và API tương ứng bị chặn ngay.

---

## 2. Cấu trúc thư mục (solution)

```
MANAGERMENT STUDENT-SIMS\                 ← thư mục solution (gốc repo)
├─ MANAGERMENT STUDENT-SIMS.slnx          ← file solution
├─ PROJECT-CONTEXT.md                     ← file này
├─ MANAGERMENT STUDENT-SIMS\              ← PROJECT WEB
│   ├─ Program.cs                         ← cấu hình app, đăng ký dịch vụ, khởi tạo database
│   ├─ appsettings.json                   ← cấu hình chung (KHÔNG chứa mật khẩu/khóa bí mật)
│   ├─ appsettings.Development.json
│   ├─ Setup-GoogleLogin.ps1              ← bật đăng nhập Google trên 1 máy (khóa lưu ở user-secrets)
│   ├─ Setup-SharedDatabase.ps1           ← trỏ máy vào database SQL chung online (Azure)
│   ├─ App_Data\                          ← DỮ LIỆU học vụ (CSV) + file tải lên  ⚠️ xem mục 4
│   ├─ Backend\
│   │   ├─ Api\                           ← REST API /api/v1 (JWT + cookie, Swagger)
│   │   ├─ Areas\Admin|Teacher|Student\Controllers\   ← controller của 3 vai trò
│   │   ├─ Controllers\                   ← Account (đăng nhập, hồ sơ), Notifications, Payments…
│   │   ├─ Contexts\                      ← interface cho dữ liệu SQL (tài khoản, học phí…)
│   │   ├─ Data\SqlDatabase.cs            ← kết nối SQL Server + chạy script khởi tạo
│   │   ├─ DataCSV\                       ← toàn bộ code đọc/ghi file CSV
│   │   ├─ Repositories\SqlRepositories.cs← code đọc/ghi SQL Server
│   │   ├─ Models\                        ← model, view model
│   │   ├─ Services\                      ← nghiệp vụ (điểm, đăng ký, học phí, điểm danh, bài tập…)
│   │   └─ Infrastructure\
│   ├─ Database\
│   │   ├─ SimsDb.sql                     ← script tạo database + bảng + bản chụp dữ liệu (web chạy mỗi lần F5)
│   │   ├─ Export-Snapshot.ps1            ← chụp dữ liệu SQL hiện tại vào SimsDb.sql để chia sẻ qua git
│   │   └─ Copy-LocalToShared.ps1         ← chuyển dữ liệu từ LocalDB lên database chung online
│   ├─ Frontend\
│   │   ├─ Views\, Areas\                 ← giao diện Razor (.cshtml)
│   │   ├─ Styles\app.css                 ← nguồn Tailwind
│   │   └─ wwwroot\                       ← CSS, JS, ảnh mà web phục vụ (KHÔNG phải wwwroot ở gốc project)
│   └─ docs\
│       ├─ API.md                         ← tài liệu REST API
│       ├─ DATABASE.md                    ← cách lưu dữ liệu, chia sẻ dữ liệu SQL
│       └─ TEAM-SETUP.md                  ← hướng dẫn cho thành viên: pull, chạy, Google, database chung
├─ UnitTest-SIMS\                         ← 141 unit test (xUnit)
└─ IntegrationTest-SIMS\                  ← 160 integration test (chạy cả web trong bộ nhớ)
```

Ghi chú: web root là **`Frontend/wwwroot`** (cấu hình trong `Program.cs`). Ảnh cho giao diện đặt ở
`Frontend/wwwroot/images/...`, gọi trong view bằng `~/images/...`. Không có thư mục `wwwroot` ở gốc project.

---

## 3. Dữ liệu được lưu ở đâu (quan trọng)

Dữ liệu chia làm **2 nơi**:

### 3.1 SQL Server – database `SimsDb`
Bảng: `Users` (tài khoản + mã băm mật khẩu), `Roles`, `Permissions` (ma trận phân quyền), `PasswordResetTokens`,
`Payments` (thanh toán học phí), `FeeCharges` (khoản phí), `PaymentOrders`, `AuditLogs` (nhật ký), `SnapshotInfo`.

- Mặc định dùng **LocalDB**: `(localdb)\MSSQLLocalDB`, database `SimsDb`.
  File thật nằm ở **`C:\Users\<tên>\SimsDb.mdf`** và `SimsDb_log.ldf` (LocalDB tự đặt, không nằm trong project).
- **Mỗi máy có LocalDB riêng** → dữ liệu SQL không tự đồng bộ giữa các máy. LocalDB không cho máy khác kết nối vào.
- Web **tự tạo/cập nhật** database khi F5 bằng `Database/SimsDb.sql`. Script an toàn khi chạy lại: chỉ tạo phần thiếu;
  bản chụp dữ liệu có số phiên bản, mỗi database chỉ nạp mỗi phiên bản **một lần**, lỗi thì tự hoàn tác và web vẫn chạy.
- Muốn cả nhóm dùng chung: tạo **Azure SQL** rồi mỗi người chạy `Setup-SharedDatabase.ps1` (xem `docs/TEAM-SETUP.md` mục 5).
  **Chưa tạo** database Azure (đang chờ chủ dự án đăng ký).

### 3.2 File CSV – `MANAGERMENT STUDENT-SIMS\App_Data\*.csv` (16 file, ĐỀU ĐANG ĐƯỢC WEB DÙNG)
`students`, `faculties`, `courses`, `majors`, `curriculum`, `semesters`, `classsections`, `registrationperiods`,
`enrollments`, `graderecords`, `attendancerecords`, `attendancesessions`, `assignments`, `submissions`,
`coursematerials`, `notifications`.

- Đồng bộ giữa các máy **qua git** (push/pull). Web ghi trực tiếp vào các file này khi chạy.
- Các CSV cũ `users, permissions, roles, passwordresettokens, payments, feecharges, auditlog` **đã chuyển vào SQL**
  và đã bỏ khỏi `App_Data` — **không tạo lại chúng**.

### 3.3 File tải lên – `App_Data\avatars\`, `App_Data\uploads\`
Ảnh đại diện, file đính kèm bài tập, bài nộp, tài liệu. **Có trên git** để cả nhóm thấy.
`App_Data\DataProtectionKeys\` là khóa cookie đăng nhập của **từng máy**: không lên git, không xóa.

### 3.4 Bí mật (KHÔNG BAO GIỜ đưa vào code/repo)
Lưu bằng `dotnet user-secrets` (trong hồ sơ Windows, ngoài project), mỗi máy tự cài:
- `Jwt:Key` – khóa ký token API.
- `Authentication:Google:ClientId`, `Authentication:Google:ClientSecret` – đăng nhập Google (`Setup-GoogleLogin.ps1`).
- `ConnectionStrings:SimsDb` khi dùng database chung (`Setup-SharedDatabase.ps1`).

---

## 4. ⛔ TUYỆT ĐỐI KHÔNG XÓA / KHÔNG SỬA TAY

| Thứ | Vì sao |
|---|---|
| `App_Data\*.csv` (16 file) | Dữ liệu học vụ thật của web. Xóa là mất sinh viên, lớp, điểm, điểm danh… |
| `App_Data\avatars\`, `App_Data\uploads\` | File người dùng tải lên; CSV trỏ tới chúng |
| `App_Data\DataProtectionKeys\` | Xóa → mọi người bị đăng xuất, token cũ hỏng |
| `Database\SimsDb.sql` | Web chạy file này mỗi lần F5. Sửa sai một dấu `'` là web **không khởi động** (đã xảy ra 24/11) |
| `Database\*.ps1`, `Setup-*.ps1` | Script chia sẻ dữ liệu / cài đặt cho nhóm |
| `Backend\DataCSV\*` | Code đọc/ghi CSV — dù tên có "Csv" vẫn đang dùng, không phải code thừa |
| `Backend\Data\SqlDatabase.cs`, `Backend\Repositories\SqlRepositories.cs`, `Backend\Contexts\*` | Tầng SQL Server |
| `Backend\Api\*` | REST API |
| `Frontend\wwwroot\css\tailwind.css` | CSS đã biên dịch; thiếu thì build báo lỗi |
| `UnitTest-SIMS\`, `IntegrationTest-SIMS\` | Bộ test (301 test) |
| `C:\Users\<tên>\SimsDb.mdf` / `.ldf` | Database thật — không xóa/di chuyển khi LocalDB đang chạy |
| `node_modules\`, `package.json`, `package-lock.json` | Cần để biên dịch lại Tailwind |

**Không được làm:**
- Không sửa `users.csv`, `App_Data` bằng tay; không seed lại / ghi đè dữ liệu.
- Không `git reset --hard` / restore toàn bộ repo trên máy chủ dự án khi chưa hỏi (mất dữ liệu chưa push).
- Không đưa mật khẩu, khóa API, ClientSecret, chuỗi kết nối có mật khẩu vào bất kỳ file nào trong repo.
- Không xóa `Program.cs` phần đăng ký dịch vụ SQL / khởi tạo database.

**Đã dọn (không cần tìm lại):** thư mục `work/` (bản build thử cũ), `design-review/`, các docs cũ (FILE-MOVES, PROGRESS,
TAILWIND*, design-*, DECISIONS), `Backend/Diagnostics`, `Frontend/wwwroot/lib` (jQuery/Bootstrap không dùng),
`wwwroot` ở gốc project (ảnh trùng), các thư mục backup `App_Data/_backup-*`, cache npm. Tất cả nằm trong Thùng rác
của máy chủ dự án, không phải mất do lỗi.

---

## 5. Những gì đã làm (theo thứ tự)

1. **Dịch giao diện sang tiếng Anh**; sửa tên cookie theo từng thư mục (2 bản copy dự án không đá nhau).
2. **Kiểm thử E2E toàn bộ 88 chức năng**, rồi sửa lỗi theo 5 đợt:
   - Đợt 1 – phân quyền: thêm kiểm tra quyền cho các trang Giảng viên/Sinh viên; trang AccessDenied không còn vòng lặp;
     email sinh viên không trùng; username sinh viên = mã sinh viên.
   - Đợt 2 – thông báo khi khóa bảng điểm, chữ nút "Lock & publish grades".
   - Đợt 3 – sắp xếp học kỳ đúng (mới nhất trước, theo ngày), tự chọn học kỳ hiện tại.
   - Đợt 4 – giao diện lịch trên màn hình nhỏ.
   - Đợt 5 – tiêu đề file CSV xuất ra bằng tiếng Anh, giới tính, thông báo lỗi, bỏ nút PDF không hoạt động…
3. **REST API** `/api/v1` cho cả 3 vai trò (đọc dữ liệu), đăng nhập JWT hoặc cookie, chống CSRF, Swagger
   (`/swagger` khi chạy Development). Tài liệu: `docs/API.md`.
4. **Lịch học**: lớp kết thúc ở mốc sớm hơn giữa *ngày cuối học kỳ* và *3 tháng sau khi mở lớp*; lịch Giảng viên/Admin
   không còn hiện lớp mãi mãi.
5. **Tải ảnh**: nhận cả `.jpeg`/`.jfif` (trước chỉ `.jpg`); file không có trên máy → báo 404 rõ ràng thay vì lỗi 500.
6. **Chuyển tài khoản, phân quyền, học phí, nhật ký sang SQL Server** (`SimsDb`); sửa lỗi trang Audit Logs luôn báo
   "0 records".
7. **Dọn dự án** (mục 4) và gom code CSV vào `Backend/DataCSV`.
8. **Bộ test**: `UnitTest-SIMS` (141 test) và `IntegrationTest-SIMS` (160 test, chạy cả web trong bộ nhớ với dữ liệu
   và database riêng, không đụng dữ liệu thật).
9. **Chia sẻ cho nhóm**:
   - Bản chụp dữ liệu SQL có số phiên bản trong `SimsDb.sql` (`Export-Snapshot.ps1`).
   - Ảnh/file tải lên đưa lên git.
   - Sửa lỗi dấu `'` thừa làm web không khởi động.
   - Script cài Google (`Setup-GoogleLogin.ps1`) và hướng dẫn `docs/TEAM-SETUP.md`.
10. **Sửa nút "+ Add class section" không mở** (lỗi JavaScript do dấu `'` trong câu xác nhận) và trang
    **Course Assignment** không chạy JS (khai báo biến 2 lần trong `sections.js`).
11. **Hỗ trợ database chung online** (Azure SQL): `Setup-SharedDatabase.ps1`, `Copy-LocalToShared.ps1`.
12. **Sao lưu** database ra `D:\...\Applied Programming and Design\SQL Sever\SimsDb.bak` (24/11, 22:50) kèm bản
    `SimsDb.sql` mới nhất (thư mục này nằm ngoài repo).

---

## 6. Việc còn dang dở / cần biết

- **Database chung chưa có**: chủ dự án cần tạo Azure SQL (`docs/TEAM-SETUP.md` mục 5). Trước đó mỗi máy vẫn dùng
  LocalDB riêng; muốn gửi dữ liệu SQL cho nhóm thì chạy `Database\Export-Snapshot.ps1` rồi commit + push.
- **Đợt đăng ký học kỳ Mùa Xuân 2026-2027 đang Close** → sinh viên không đăng ký được. Admin mở ở
  Course Registration Management → **Open** (hoặc Edit dates).
- **Google**: mỗi máy tự chạy `Setup-GoogleLogin.ps1` với ClientId/Secret nhận riêng; Gmail phải được thêm vào
  *Test users* trong Google Cloud Console và trùng email tài khoản SIMS.
- **Repo đang Public** mà có mã băm mật khẩu, email thật, ảnh và bài nộp → nên chuyển **Private**.
- Dữ liệu học vụ (CSV) chỉ đồng bộ qua git: **pull trước khi làm, push ngay sau khi sửa**, tránh 2 người cùng tạo
  sinh viên/lớp một lúc (dễ trùng mã). Nếu `git pull` báo *local changes would be overwritten* thì xem
  `docs/TEAM-SETUP.md` mục 1.
- LocalDB hay tự tắt khi không dùng; nếu web báo không kết nối được: `SqlLocalDB start MSSQLLocalDB` rồi F5.

---

## 7. Lệnh hay dùng

```powershell
# Chạy toàn bộ test (trong thư mục solution)
dotnet test "MANAGERMENT STUDENT-SIMS.slnx"

# Chụp dữ liệu SQL để chia sẻ qua git (trong thư mục project web)
powershell -ExecutionPolicy Bypass -File ".\Database\Export-Snapshot.ps1"

# Bật Google trên máy này
powershell -ExecutionPolicy Bypass -File ".\Setup-GoogleLogin.ps1"

# Dùng database chung / quay lại LocalDB
powershell -ExecutionPolicy Bypass -File ".\Setup-SharedDatabase.ps1"
powershell -ExecutionPolicy Bypass -File ".\Setup-SharedDatabase.ps1" -UseLocal

# Khởi động LocalDB khi web báo không kết nối được
SqlLocalDB start MSSQLLocalDB
```

Chi tiết thêm: `MANAGERMENT STUDENT-SIMS/docs/TEAM-SETUP.md`, `docs/DATABASE.md`, `docs/API.md`.
