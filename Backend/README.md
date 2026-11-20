# PLATFORM-SHOCK AI – Backend (.NET 10)

Backend cho website **PLATFORM-SHOCK AI**: nền tảng giúp nhà bán hàng theo dõi chính sách phí của
Shopee / TikTok Shop / Lazada, dự báo tác động tới từng SKU và đề xuất cách ứng phó **trước khi**
chính sách có hiệu lực. Đặc tả gốc: `../VÒNG 1.docx` (mục *FLOW WEB*). Database: **PostgreSQL**. Frontend (`.html/.js/.css` ở gốc repo) gọi toàn bộ API dưới đây – dữ liệu không còn nằm trên trình duyệt.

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
├── Dockerfile                                     # Image API + frontend (compose ở gốc repo: ../docker-compose.yml)
├── PlatformShock.slnx                             # Solution
├── src/PlatformShock.Api/
│   ├── Program.cs              # Khởi động: DI, DB, JWT, rate-limit, static frontend, map endpoint
│   ├── appsettings*.json       # Cấu hình (Development có sẵn JWT key dev)
│   ├── Domain/
│   │   ├── Platforms.cs        # Mã sàn SHO/TTK/LAZ, hệ số QC, nhóm chính sách, loại phí
│   │   └── Entities.cs         # Entity DB: User, Company, Industry, Sku, PlatformPolicy, PolicyDoc...
│   ├── Data/
│   │   ├── AppDbContext.cs     # EF Core PostgreSQL (Npgsql), cột JSON cho Dictionary/FeeSet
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
    ├── ApiTests.cs             # End-to-end toàn bộ API qua HTTP trên PostgreSQL thật
└── tests/PlatformShock.UiTests/UiFlowTests.cs  # Test giao diện trên trình duyệt Edge thật (Playwright)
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

## 4. Chạy

**Nhanh nhất (gốc repo):** `docker compose up -d --build` → http://localhost:8080, hoặc double-click `start.cmd`. Xem `../README.md`.

**Chạy dev bằng .NET** (cần .NET SDK 10 + PostgreSQL ở `localhost:5432`, user/mật khẩu `postgres`):
```bash
cd Backend
dotnet run --project src/PlatformShock.Api --urls http://localhost:5080
```
- Mở http://localhost:5080 → giao diện; `/api` → thông tin API; `/openapi/v1.json` → tài liệu API.
- Database `platformshock` được tạo tự động khi khởi động. Đổi chuỗi kết nối bằng biến `ConnectionStrings__Default`.
- Tài khoản demo (dữ liệu mẫu, đã onboard): `demo@platformshock.ai` / `demo123` hoặc `POST /api/auth/demo`.

Gọi API mẫu:
```bash
TOKEN=$(curl -s -X POST localhost:5080/api/auth/demo | sed 's/.*"token":"\([^"]*\)".*/\1/')
curl -H "Authorization: Bearer $TOKEN" localhost:5080/api/analysis/impact?platform=SHO
curl -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
     -d '{"sku":"NGB-SRM-01","platform":"SHO","whatIf":{"price":5}}' localhost:5080/api/analysis/simulate
curl -H "Authorization: Bearer $TOKEN" -F "file=@du-lieu.csv" localhost:5080/api/data/upload
```

### Frontend ↔ API
`app.js` là SPA hash-router: mỗi trang có hàm `LOAD.<trang>` gọi API rồi `VIEWS.<trang>` vẽ HTML; mọi thao tác (đăng ký, onboarding, upload, xác nhận chính sách, quyết định đề xuất, nhập số thực tế, chat...) gọi API qua hàm `api()`. Trình duyệt chỉ lưu token đăng nhập (`localStorage.psai_token`). Mở `index.html` trực tiếp bằng `file://` sẽ gọi `http://localhost:8080`.

## 5. Kiểm thử

```bash
cd Backend
dotnet test                                  # 42 test: unit + integration trên PostgreSQL thật
# Test giao diện (cần app đang chạy + Microsoft Edge):
dotnet test tests/PlatformShock.UiTests      # mặc định http://localhost:5080, đổi bằng PSAI_UI_URL
```
- Integration test dùng `WebApplicationFactory`; mỗi lớp test tạo một database tạm trên Postgres rồi xóa (server lấy từ `PSAI_TEST_PG`, mặc định `Host=localhost;Username=postgres;Password=postgres`).
- UI test (Playwright điều khiển Edge headless) đi hết luồng người dùng: đăng ký → onboarding 5 bước → dashboard → upload CSV → so sánh chính sách → AI trích xuất + xác nhận → tác động SKU/TN3 → mô phỏng → thêm đề xuất → chấp nhận đề xuất → nhập số thực tế → phân bổ → cảnh báo → trợ lý → lịch sử → đăng xuất/đăng nhập; và fail nếu có bất kỳ lỗi JS hoặc HTTP ≥ 400 ngoài dự kiến.

## 6. Docker

`../docker-compose.yml` gồm 2 service:
- **db**: `postgres:17-alpine`, healthcheck, volume `pgdata`; không mở cổng ra ngoài.
- **api**: build từ `Backend/Dockerfile` (2 stage sdk → aspnet, user không phải root, cổng 8080), chờ db healthy, phục vụ luôn frontend tại `/`; volume `appdata` giữ khóa JWT tự sinh.

| Biến (file `.env` cạnh docker-compose.yml, tùy chọn) | Ý nghĩa | Mặc định |
|---|---|---|
| `PORT` | Cổng truy cập | `8080` |
| `POSTGRES_PASSWORD` | Mật khẩu DB nội bộ | `platformshock` |
| `JWT_KEY` | Khóa ký JWT (≥32 ký tự); trống = tự sinh và lưu trong volume | trống |
| `GOOGLE_CLIENT_ID` | Bật nút đăng nhập Google | trống (tắt) |

Cấu hình ứng dụng (biến môi trường kiểu `Section__Key`):

| Biến | Ý nghĩa | Mặc định |
|---|---|---|
| `ConnectionStrings__Default` | Chuỗi kết nối PostgreSQL | `Host=localhost;Port=5432;Database=platformshock;Username=postgres;Password=postgres` |
| `Auth__JwtKey` / `Auth__KeyFile` | Khóa JWT / file lưu khóa tự sinh | trống / `data/jwt.key` |
| `Auth__GoogleClientId` | Client ID Google OAuth | trống |
| `Auth__SeedDemoUser` | Tạo tài khoản demo khi khởi động | `true` |
| `Frontend__Path` | Thư mục frontend phục vụ tĩnh | Development: gốc repo · container: `/app/frontend` |
| `RateLimit__AuthPerMinute` | Giới hạn đăng nhập/đăng ký mỗi IP/phút | `10` |

---

## 7. Trạng thái & việc tiếp theo (lưu context)

**Trạng thái (20/11/2026):**
- Database: **PostgreSQL** (EF Core Npgsql). Frontend đã **nối hoàn toàn với API**, bỏ dữ liệu giả trong `data.js`.
- 42/42 test API (trên Postgres thật) + 2/2 test giao diện trên Edge đều pass. `start.ps1` (nhánh .NET) đã chạy thử và test UI pass trên bản đó.
- Lỗi đã phát hiện nhờ test UI và đã sửa: rate-limit áp nhầm cho `/api/auth/me` (gây 429 khi dùng bình thường), crash khi chưa tải được phiên, tab đăng ký còn giữ sau khi đăng xuất, thiếu favicon.
- Docker Desktop đã cài nhưng trên máy phát triển **cần khởi động lại máy** (và bật Virtualization trong BIOS nếu chưa) thì engine mới chạy; `docker compose config` đã kiểm tra hợp lệ, image chưa được build thực tế trên máy này.

**Hướng mở rộng:**
1. Trợ lý AI & trích xuất chính sách đang dùng luật/regex (offline). Thay bằng LLM + RAG trên thư viện chính sách, giữ nguyên contract `PolicyExtraction`.
2. Mô hình cầu tuyến tính → mô hình dự báo ML khi có dữ liệu thật; phân bổ tỉ lệ → bài toán tối ưu có ràng buộc (LP).
3. Mỗi sàn chỉ có 1 phiên bản phí chờ hiệu lực; cần danh sách phiên bản nếu nhiều đợt thay đổi chồng nhau.
4. `EnsureCreated` → EF Migrations khi cần nâng cấp schema mà giữ dữ liệu.
5. Kết nối API chính thức của sàn (Giai đoạn 2), đọc PDF chính sách, theo dõi giá đối thủ.
