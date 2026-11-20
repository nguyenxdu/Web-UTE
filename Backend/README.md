# PLATFORM-SHOCK AI – Backend (.NET 10)

Backend cho website **PLATFORM-SHOCK AI**: nền tảng giúp nhà bán hàng theo dõi chính sách phí của
Shopee / TikTok Shop / Lazada, dự báo tác động tới từng SKU và đề xuất cách ứng phó **trước khi**
chính sách có hiệu lực. Đặc tả gốc: `../VÒNG 1.docx` (mục *FLOW WEB*). Frontend: các file `.html/.js/.css` ở thư mục gốc repo.

> Mọi phép tính tiền (phí, lợi nhuận, giá hòa vốn) là **công thức xác định**, không giao cho mô hình
> ngôn ngữ. "AI" chỉ trích xuất văn bản, mô phỏng và đề xuất – người bán quyết định cuối cùng.

---

## 1. Đã làm được gì

| Bước trong flow (docx) | Chức năng backend | Endpoint chính |
|---|---|---|
| B1 – Đăng ký/Đăng nhập (M1) | Email + mật khẩu (PBKDF2), JWT, Google ID token, tài khoản demo, rate-limit chống dò mật khẩu | `POST /api/auth/register · login · google · demo`, `GET /api/auth/me` |
| B2 – Thiết lập kinh doanh (M2) | Doanh nghiệp, ngành hàng, số shop mỗi sàn, sinh mã shop `ABC-NGB-SHO-001`, kiểm tra điều kiện onboarding | `/api/company`, `/api/company/industries`, `/api/company/shops`, `PUT /api/company/onboarding` |
| B4 – Nhập dữ liệu (M3) | Upload **CSV/XLSX** (≤20MB), tự **chuẩn hóa tên cột** giữa các sàn, gộp dòng theo SKU, báo thiếu dữ liệu, xem trước (`dryRun`), file mẫu, dữ liệu mẫu | `POST /api/data/upload`, `GET /api/data/template`, `POST /api/data/sample`, `GET /api/data/mapping` |
| Quản lý SKU | CRUD, tìm kiếm, lọc ngành, cờ tồn kho thấp / tỷ lệ hoàn cao | `/api/skus` |
| B5 – Phân tích & Dashboard (M4) | Doanh thu/LN theo sàn, baseline, lịch sử 6 tháng, hiệu quả SKU, AI tóm tắt | `GET /api/analysis/dashboard` |
| B6 – Thu thập chính sách | Biểu phí hiện tại + sắp hiệu lực, thư viện văn bản (giữ bản cũ gần nhất), **AI trích xuất** từ văn bản / file `.txt .md .docx` → người dùng xác nhận → áp dụng | `GET /api/policies`, `/docs`, `POST /extract`, `/extract-file`, `POST /api/policies` |
| B7 – So sánh chính sách (TN1) | Bảng so sánh theo sàn/nhóm/ngành, **tổng phí** cho đơn mẫu (không kết luận theo 1 mức phí) | `GET /api/policies/compare` |
| B8 – Cảnh báo | Cảnh báo chính sách sắp hiệu lực + SKU có nguy cơ lỗ/giảm ≥30% LN, trạng thái đã đọc | `/api/alerts` |
| B9 – Tác động SKU (TN2) | Giá hiện tại · biên LN hiện tại · biên LN mới · giá mới để giữ biên · mức ảnh hưởng | `GET /api/analysis/impact` |
| B10 – So sánh LN đa sàn (TN3) | Cùng SKU trên 3 sàn: giá vốn, phí sàn, QC, KM, vận hành, LN ròng | `GET /api/analysis/compare/{sku}` |
| B11 – Mô phỏng chiến lược | 4 kịch bản (giữ giá / tăng giá bù phí / tối ưu KM-QC / Flash Sale trước hiệu lực) + What-if, giới hạn tồn kho, AI chọn LN cao nhất | `POST /api/analysis/simulate` |
| B12 – Phân bổ đa sàn | Phân bổ tồn kho, ngân sách QC/KM theo LN dự kiến, kiểm tra năng lực xử lý đơn | `GET /api/analysis/allocate` |
| B13 – Báo cáo & đề xuất | Top 5 đề xuất, chấp nhận/từ chối/hoàn tác, đề xuất tự chọn từ mô phỏng | `/api/report/recommendations`, `/api/report/custom` |
| B14 – Theo dõi hiệu quả | Dự báo vs thực tế theo tuần, độ chính xác = 1 − MAPE | `/api/report/tracking` |
| Policy History | Lịch sử văn bản; kích hoạt biểu phí khi tới ngày (job nền mỗi giờ + thủ công) | `GET /api/policies/history`, `POST /api/policies/{p}/activate` |
| AI Chat Assistant | Trả lời: sàn đổi phí gì, SKU nào lỗ, nên bán sàn nào, tổng LN, hỏi theo SKU | `/api/assistant/ask`, `/api/assistant/messages` |
| Lịch sử hoạt động | 50 thao tác gần nhất | `GET /api/activity` |
| Hạ tầng | Health check, OpenAPI, phục vụ frontend tĩnh, ProblemDetails, CORS | `/health`, `/openapi/v1.json`, `/` |

Mỗi doanh nghiệp là một **tenant** riêng: SKU, biểu phí, đề xuất… đều gắn `CompanyId` lấy từ JWT (đã có test chứng minh tài khoản B không đọc được dữ liệu tài khoản A).

---

## 2. Cấu trúc thư mục

```
Backend/
├── Dockerfile, docker-compose.yml, .env.example   # Build & deploy
├── PlatformShock.slnx                             # Solution
├── src/PlatformShock.Api/
│   ├── Program.cs              # Khởi động: DI, DB, JWT, rate-limit, static frontend, map endpoint
│   ├── appsettings*.json       # Cấu hình (Development có sẵn JWT key dev)
│   ├── Domain/
│   │   ├── Platforms.cs        # Mã sàn SHO/TTK/LAZ, hệ số QC, nhóm chính sách, loại phí
│   │   └── Entities.cs         # Entity DB: User, Company, Industry, Sku, PlatformPolicy, PolicyDoc...
│   ├── Data/
│   │   ├── AppDbContext.cs     # EF Core SQLite, cột JSON cho Dictionary/FeeSet
│   │   └── SeedData.cs         # Dữ liệu mô phỏng (giống frontend data.js)
│   ├── Contracts/Requests.cs   # Request DTO + validation (DataAnnotations)
│   ├── Services/
│   │   ├── Analysis/           # ❤ Lõi tính toán – hàm thuần, không phụ thuộc DB
│   │   │   ├── Portfolio.cs        # Ảnh chụp dữ liệu 1 doanh nghiệp
│   │   │   ├── FeeEngine.cs        # Công thức phí / LN / giá giữ biên
│   │   │   ├── ImpactAnalyzer.cs   # B5, B9 (TN2), B10 (TN3)
│   │   │   ├── PolicyComparer.cs   # B7 (TN1)
│   │   │   ├── PolicyExtractor.cs  # B6: đọc văn bản chính sách → tham số
│   │   │   ├── Simulator.cs        # B11
│   │   │   ├── Allocator.cs        # B12
│   │   │   ├── AlertBuilder.cs     # B8
│   │   │   ├── RecommendationBuilder.cs # B13
│   │   │   ├── Assistant.cs        # Trợ lý AI
│   │   │   └── Fmt.cs              # Định dạng số tiếng Việt
│   │   ├── Import/             # TableReader (CSV/XLSX), SkuImporter (chuẩn hóa cột), DocumentText (docx/txt)
│   │   ├── Auth/               # AuthOptions, TokenService (JWT), AccountService, GoogleTokenVerifier
│   │   ├── PolicyService.cs    # Áp dụng / kích hoạt chính sách + job nền
│   │   └── ActivityExtensions.cs
│   └── Endpoints/              # Mỗi file = một nhóm API (Auth, Company, Data, Sku, Policy, Analysis, Alert, Report, Assistant)
└── tests/PlatformShock.Tests/
    ├── AnalysisTests.cs        # Công thức (đối chiếu ví dụ docx + frontend)
    ├── ImportAndExtractTests.cs# CSV/XLSX/docx + trích xuất chính sách
    └── ApiTests.cs             # End-to-end toàn bộ flow qua HTTP
```

Luồng một request: **Endpoint** (xác thực, validate, đọc DB) → `Portfolio.LoadAsync` → **Analysis** (tính thuần) → JSON.

---

## 3. Công thức chính (FeeEngine)

```
Phí sàn/đơn  = giá × (%hoa hồng theo ngành + %thanh toán + %dịch vụ) + phí cố định/đơn
QC/đơn       = QC × hệ số sàn (SHO 1.0 · TTK 1.6 · LAZ 0.8)
LN/đơn       = giá − giá vốn − phí sàn − QC − voucher − (đóng gói + ship)
Giá giữ LN   = (chi phí không phụ thuộc giá + phí cố định mới + LN mục tiêu) ÷ (1 − %phí mới)
Giá giữ biên = (chi phí không phụ thuộc giá + phí cố định mới) ÷ (1 − %phí mới − biên hiện tại)
```
Ví dụ tài liệu (giá 100.000, vốn 60.000, phí 10% → 15%): LN 30.000 → 25.000; giá giữ LN ≈ 105.882đ — có test kiểm chứng.

Mô phỏng nhu cầu: tuyến tính theo độ co giãn giá (mặc định −1,3). Các chỗ đơn giản hóa có chủ đích được đánh dấu `ponytail:` trong code kèm hướng nâng cấp.

---

## 4. Chạy local

Yêu cầu: .NET SDK 10+.

```bash
cd Backend
dotnet run --project src/PlatformShock.Api --urls http://localhost:5080
```
- Mở http://localhost:5080 → frontend; http://localhost:5080/api → thông tin API; `/openapi/v1.json` → tài liệu API.
- Môi trường Development tự dùng JWT key dev, DB `src/PlatformShock.Api/data/platformshock.db`.
- Tài khoản demo (dữ liệu mẫu, đã onboard): `demo@platformshock.ai` / `demo123` hoặc `POST /api/auth/demo`.

Gọi API mẫu:
```bash
TOKEN=$(curl -s -X POST localhost:5080/api/auth/demo | sed 's/.*"token":"\([^"]*\)".*/\1/')
curl -H "Authorization: Bearer $TOKEN" localhost:5080/api/analysis/impact?platform=SHO
curl -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
     -d '{"sku":"NGB-SRM-01","platform":"SHO","whatIf":{"price":5}}' localhost:5080/api/analysis/simulate
curl -H "Authorization: Bearer $TOKEN" -F "file=@du-lieu.csv" localhost:5080/api/data/upload
```

## 5. Kiểm thử

```bash
cd Backend
dotnet test          # 42 test: unit (công thức, import, trích xuất) + integration (toàn bộ API)
```
Integration test dùng `WebApplicationFactory` + SQLite tạm, chạy API thật qua HTTP.

## 6. Build & deploy bằng Docker

```bash
cd Backend
cp .env.example .env            # đổi JWT_KEY thành chuỗi ngẫu nhiên ≥ 32 ký tự
docker compose up -d --build
# → http://localhost:8080
```
- Image 2 stage (sdk → aspnet), chạy user không phải root, cổng 8080.
- Frontend được copy vào `/app/frontend`; chỉ phục vụ file `.html/.js/.css` cấp gốc (không lộ mã nguồn/DB).
- Dữ liệu SQLite trong volume `psai-data` (`/app/data`), không mất khi xóa container.
- Thiếu `JWT_KEY` → compose báo lỗi; app production cũng từ chối khởi động nếu key < 32 ký tự.

Không dùng compose:
```bash
docker build -f Backend/Dockerfile -t platform-shock-ai .      # chạy ở GỐC repo
docker run -d -p 8080:8080 -e Auth__JwtKey=<key-32-ky-tu> -v psai-data:/app/data platform-shock-ai
```

### Biến cấu hình

| Biến môi trường | Ý nghĩa | Mặc định |
|---|---|---|
| `Auth__JwtKey` | Khóa ký JWT (**bắt buộc**, ≥32 ký tự) | — |
| `Auth__GoogleClientId` | Client ID Google OAuth; trống = tắt đăng nhập Google (API trả 501) | trống |
| `Auth__SeedDemoUser` | Tạo tài khoản demo khi khởi động | `true` |
| `Auth__TokenHours` | Hạn token | `24` |
| `ConnectionStrings__Default` | Chuỗi kết nối SQLite | `Data Source=data/platformshock.db` |
| `Frontend__Path` | Thư mục frontend để phục vụ tĩnh | trống (container: `/app/frontend`) |
| `Cors__Origins__0..n` | Origin được phép gọi API (khi frontend chạy domain khác) | trống |
| `RateLimit__AuthPerMinute` | Giới hạn request `/api/auth/*` mỗi IP/phút | `10` |

---

## 7. Trạng thái & việc tiếp theo (lưu context)

**Trạng thái (20/11/2026):**
- Backend hoàn chỉnh theo flow docx, build sạch không warning, **42/42 test pass**.
- Bản publish Release đã chạy thử với cấu hình production (như trong container): health, frontend, demo, dashboard, mô phỏng, trợ lý đều OK, số liệu khớp frontend.
- Docker Desktop đã cài, WSL2 đã bật nhưng **máy cần khởi động lại** (và bật Virtualization trong BIOS nếu chưa) thì Docker engine mới chạy. Sau khi reboot: `cd Backend && cp .env.example .env && docker compose up -d --build`.

**Chưa làm / hướng mở rộng:**
1. **Nối frontend với API**: `app.js` hiện vẫn tính bằng dữ liệu `data.js` + `localStorage`. Mỗi hàm frontend đã có endpoint tương ứng ở bảng mục 1 (VD `impactRows()` → `GET /api/analysis/impact`, `simulate()` → `POST /api/analysis/simulate`, `answer()` → `POST /api/assistant/ask`, `A.onFile` → `POST /api/data/upload`).
2. Trợ lý AI & trích xuất chính sách đang dùng luật/regex (chạy offline). Thay bằng LLM + RAG trên thư viện chính sách, giữ nguyên contract `PolicyExtraction`.
3. Mô hình cầu tuyến tính → mô hình dự báo ML khi có dữ liệu thật; phân bổ tỉ lệ → bài toán tối ưu có ràng buộc (LP).
4. Mỗi sàn hiện chỉ có 1 phiên bản phí chờ hiệu lực; cần danh sách phiên bản nếu nhiều đợt thay đổi chồng nhau.
5. `EnsureCreated` → EF Migrations khi cần nâng cấp schema mà giữ dữ liệu; SQLite → PostgreSQL khi nhiều người dùng.
6. Kết nối API chính thức của sàn (Giai đoạn 2), đọc PDF chính sách, theo dõi giá đối thủ.
