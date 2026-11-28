# PLATFORM-SHOCK AI

Nền tảng AI giúp nhà bán hàng Shopee / TikTok Shop / Lazada **biết trước chính sách phí mới ảnh hưởng thế nào tới từng sản phẩm** và nên làm gì trước khi lợi nhuận giảm.

- **Frontend**: `index.html`, `app.js`, `data.js`, `styles.css` (vanilla JS) – gọi API backend.
- **Backend**: `Backend/` – .NET 10 Minimal API + PostgreSQL ([chi tiết](Backend/README.md)).
- **Đặc tả**: `VÒNG 1.docx` · sơ đồ luồng: `flow.html`.

## Chạy nhanh

**Cách 1 – Docker (khuyên dùng, chỉ cần cài Docker Desktop):**
1. Cài [Docker Desktop](https://www.docker.com/products/docker-desktop/) (Windows: bật WSL 2 / Virtualization theo hướng dẫn cài, có thể phải khởi động lại máy).
2. **Mở Docker Desktop** và chờ đến khi báo "Engine running" (nếu không sẽ gặp lỗi `cannot find ... dockerDesktopLinuxEngine`).
3. Lấy code về rồi chạy ở thư mục gốc repo:
```bash
git clone <url-repo> platform-shock-ai
cd platform-shock-ai
docker compose up -d --build
```
Mở http://localhost:8080. Không cần cấu hình thêm: database PostgreSQL, API và giao diện chạy cùng lúc; khóa JWT tự sinh.

**Cách 2 – Double-click `start.cmd`** (Windows): dùng Docker nếu Docker Desktop đang chạy; nếu không, tự chạy bằng .NET SDK 10 với PostgreSQL ở `localhost:5432` (user `postgres` / mật khẩu `postgres`, hoặc đặt biến `PSAI_DB` = chuỗi kết nối). Trình duyệt tự mở khi sẵn sàng.

**Tài khoản demo** (đã có dữ liệu mẫu): `demo@platformshock.ai` / `demo123`, hoặc bấm “Xem demo với dữ liệu mẫu”.

## Dừng / xóa dữ liệu
```bash
docker compose down        # dừng, giữ dữ liệu
docker compose down -v     # dừng và xóa toàn bộ dữ liệu (DB, khóa JWT)
```
