# PLATFORM-SHOCK AI

Nền tảng AI giúp nhà bán hàng Shopee / TikTok Shop / Lazada **biết trước chính sách phí mới ảnh hưởng thế nào tới từng sản phẩm** và nên làm gì trước khi lợi nhuận giảm. Có thêm vai trò **System Admin** quản trị kho chính sách, doanh nghiệp và nhật ký.

- **Frontend**: `index.html`, `app.js`, `tools.js` (Tính giá), `feesim.js` (Mô phỏng), `admin.js` (Admin), `data.js`, `styles.css` – vanilla JS, gọi API backend.
- **Backend**: `Backend/` – .NET 10 Minimal API + PostgreSQL ([chi tiết](Backend/README.md)).
- **Đặc tả**: `VÒNG 1.docx`, `FixEssueWeb.pdf` · checklist các thay đổi: [README_FIX_ISSUES.md](README_FIX_ISSUES.md).

---

## 1. Hướng dẫn chạy

### Cách 1 – Docker (khuyên dùng)
1. Cài [Docker Desktop](https://www.docker.com/products/docker-desktop/) (Windows: bật WSL 2 / Virtualization theo hướng dẫn cài, có thể phải khởi động lại máy).
2. **Mở Docker Desktop** và chờ đến khi báo "Engine running" (nếu không sẽ gặp lỗi `cannot find ... dockerDesktopLinuxEngine`).
3. Ở thư mục gốc repo:
   ```bash
   git clone <url-repo> platform-shock-ai
   cd platform-shock-ai
   docker compose up -d --build
   ```
4. Chờ khoảng 1 phút rồi mở **http://localhost:8080**. Kiểm tra sẵn sàng: http://localhost:8080/health trả về `Healthy`.

Database PostgreSQL, API và giao diện chạy cùng lúc; khóa JWT tự sinh; tài khoản demo và admin được tạo sẵn.

### Nâng cấp từ bản cũ (đã từng chạy `docker compose` trước đây)
Bản mới thay đổi cấu trúc database (gian hàng, Tính giá, thư viện phí theo danh mục, kho chính sách Admin…). Với database cũ, container `platform-shock-ai` **dừng và báo lỗi** `Database đang ở phiên bản schema ...` thay vì tự xóa dữ liệu. Chọn một trong hai:

```bash
# Cách A – xóa dữ liệu cũ rồi chạy lại (dữ liệu demo/admin được tạo lại tự động)
docker compose down -v
docker compose up -d --build

# Cách B – giữ volume, cho ứng dụng tự tạo lại database khi schema đổi (cũng MẤT dữ liệu cũ)
RESET_DB_ON_UPGRADE=true docker compose up -d --build        # bash / Git Bash
$env:RESET_DB_ON_UPGRADE="true"; docker compose up -d --build  # PowerShell
```
Xem log nếu không vào được trang: `docker compose logs api --tail 50`.

### Cách 2 – Double-click `start.cmd` (Windows)
Dùng Docker nếu Docker Desktop đang chạy; nếu không, tự chạy bằng .NET SDK 10 với PostgreSQL ở `localhost:5432` (user `postgres` / mật khẩu `postgres`, hoặc đặt biến `PSAI_DB` = chuỗi kết nối). Trình duyệt tự mở khi sẵn sàng.

### Cách 3 – Chạy bằng .NET, không cần PostgreSQL (SQLite)
```bash
cd Backend
Database__Provider=sqlite ConnectionStrings__Default="Data Source=psai.db" dotnet run --project src/PlatformShock.Api --urls http://localhost:5080
```
Mở http://localhost:5080. (PowerShell: `$env:Database__Provider="sqlite"; $env:ConnectionStrings__Default="Data Source=psai.db"; dotnet run --project src/PlatformShock.Api --urls http://localhost:5080`.)

### Dừng / xóa dữ liệu
```bash
docker compose down        # dừng, giữ dữ liệu
docker compose down -v     # dừng và xóa toàn bộ dữ liệu (DB, khóa JWT)
```

---

## 2. Tài khoản mặc định

| Vai trò | Email | Mật khẩu | Vào trang |
|---|---|---|---|
| **System Admin** | `admin@platformshock.ai` | `admin123` | `#/admin` – Dashboard Admin, Quản lý chính sách, Người dùng & doanh nghiệp, Nhật ký hoạt động |
| Người bán (demo, có dữ liệu mẫu) | `demo@platformshock.ai` | `demo123` | `#/dashboard` – hoặc bấm “Xem demo với dữ liệu mẫu” ở trang đăng nhập |

- Đăng nhập admin ở **cùng trang đăng nhập** (http://localhost:8080) – hệ thống tự chuyển sang khu vực quản trị.
- Admin chỉ quản trị nền tảng, **không** xem được dữ liệu kinh doanh / SKU của doanh nghiệp.
- **Đổi mật khẩu admin khi deploy**: đặt trong file `.env` cạnh `docker-compose.yml` (hoặc biến môi trường) **trước lần chạy đầu tiên** – tài khoản chỉ được tạo nếu chưa tồn tại:
  ```env
  ADMIN_EMAIL=admin@congty.vn
  ADMIN_PASSWORD=mat-khau-manh-cua-ban
  ```
  Chạy không qua Docker: dùng biến `Auth__AdminEmail`, `Auth__AdminPassword` (tắt tạo sẵn: `Auth__SeedAdmin=false`).
- Người dùng mới tự đăng ký ở tab **Đăng ký** → đi qua 4 bước thiết lập: Thông tin công ty → Thông tin kinh doanh → Nhập dữ liệu gian hàng → Hoàn tất.

---

## 3. Tính năng chính

| Khu vực | Trang |
|---|---|
| Người bán | Tổng quan (bộ lọc thời gian/sàn/shop/ngành, KPI, cơ cấu chi phí, tác động chính sách, trạng thái SKU) · Quản lý doanh nghiệp (khóa sửa + nhập lại mật khẩu, gian hàng & file từng shop) · Quản lý SKU · Thư viện chính sách (phí theo danh mục tới cấp 3) · **Tính giá** · **Mô phỏng** lợi nhuận mỗi đơn · Phân tích lợi nhuận · Mô phỏng chiến lược · Phân bổ đa sàn · Cảnh báo · Đề xuất · Trợ lý AI · Lịch sử · Yêu cầu hỗ trợ |
| System Admin | Dashboard Admin · Quản lý chính sách (tải lên → AI đối chiếu → xác minh → công bố tới mọi doanh nghiệp) · Người dùng & doanh nghiệp (khóa/mở khóa, gói dịch vụ, yêu cầu hỗ trợ) · Nhật ký hoạt động |

---

## 4. Cấu hình (file `.env` cạnh `docker-compose.yml`, tùy chọn)

| Biến | Ý nghĩa | Mặc định |
|---|---|---|
| `PORT` | Cổng truy cập | `8080` |
| `POSTGRES_PASSWORD` | Mật khẩu DB nội bộ | `platformshock` |
| `JWT_KEY` | Khóa ký JWT (≥32 ký tự); trống = tự sinh, lưu trong volume | trống |
| `GOOGLE_CLIENT_ID` | Bật đăng nhập Google | trống (tắt) |
| `ADMIN_EMAIL` / `ADMIN_PASSWORD` | Tài khoản System Admin tạo sẵn | `admin@platformshock.ai` / `admin123` |
| `RESET_DB_ON_UPGRADE` | `true` = tự tạo lại DB khi schema thay đổi (mất dữ liệu cũ) | `false` |

---

## 5. Kiểm thử
```bash
cd Backend
dotnet test tests/PlatformShock.Tests     # 69 test unit + API. Có Postgres ở localhost:5432 thì chạy trên Postgres, không thì tự dùng SQLite
# Postgres ở chỗ khác:  PSAI_TEST_PG="Host=localhost;Port=55432;Username=postgres;Password=postgres" dotnet test tests/PlatformShock.Tests

# Test giao diện trên Microsoft Edge (cần app đang chạy):
PSAI_UI_URL=http://localhost:8080 dotnet test tests/PlatformShock.UiTests   # 3 kịch bản: người bán, admin, demo
```
