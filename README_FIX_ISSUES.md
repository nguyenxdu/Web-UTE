# Checklist sửa lỗi & bổ sung tính năng – theo `FixEssueWeb.pdf`

Nguồn yêu cầu: [FixEssueWeb.pdf](FixEssueWeb.pdf) (31 trang). Mỗi nhóm issue được làm → chạy test → commit riêng.
Ký hiệu: `[x]` đã xong và có test. Trạng thái: **52/52 mục hoàn thành** – 69 test API/unit + 3 kịch bản giao diện (Edge) đều pass.

> Hạ tầng phục vụ kiểm thử: thêm tùy chọn `Database__Provider=sqlite` để chạy app/test khi máy không có PostgreSQL
> (mặc định vẫn là PostgreSQL). Test API tự chuyển sang SQLite nếu không kết nối được Postgres.

---

## 0. Hạ tầng
- [x] **INF-1** Tùy chọn SQLite cho dev/test (mặc định PostgreSQL), test API tự fallback khi không có Postgres.
- [x] **INF-2** Kiểm tra phiên bản schema khi khởi động (EnsureCreated không tự thêm bảng mới vào DB cũ) – báo lỗi rõ ràng hoặc tự tạo lại DB nếu bật `Database__ResetOnSchemaChange=true`.

## 1. NỘI DUNG 1 – Đăng nhập & thiết lập (onboarding)
Luồng mới: **Thông tin công ty → Thông tin kinh doanh → Nhập dữ liệu gian hàng → Hoàn tất** (4 bước).
- [x] **OB-1** Bước 1 – Thông tin công ty: *Tên công ty / đơn vị kinh doanh\**, *Mã công ty (tên viết tắt)\**, *Mã số thuế* (không bắt buộc), *Loại hình kinh doanh\** (chọn), *Người đại diện / phụ trách*, *Số điện thoại liên hệ*, *Email liên hệ*; ghi chú “\* Trường bắt buộc”.
- [x] **OB-2** Bước 2 – Thông tin kinh doanh: chọn **một hoặc nhiều sàn** (thẻ Shopee / TikTok Shop / Lazada có checkbox).
- [x] **OB-3** Bảng “Khai báo số lượng shop và ngành hàng”: mỗi sàn chọn **số lượng shop** (1, 2, 3…) → hệ thống tự sinh số dòng.
- [x] **OB-4** Mỗi shop: **loại shop** (Mall / Shop thường), **tên shop**, **ngành hàng** (thanh xổ xuống chọn nhiều ngành), xóa dòng.
- [x] **OB-5** Nút **“+ Thêm sàn khác”**.
- [x] **OB-6** Quy tắc mã shop tự động: **mã công ty – mã sàn – số thứ tự shop** (VD `ADB-SHO-001`).
- [x] **OB-7** Bước 3 – Nhập dữ liệu gian hàng: bảng **Mã shop | Sàn | Tải file (file riêng cho từng shop) | Trạng thái**; có **file Excel/CSV mẫu**.
- [x] **OB-8** Bước 4 – Hoàn tất.

## 2. NỘI DUNG 2 – Tổng quan (Dashboard người bán)
- [x] **DB-1** Bộ lọc: **Thời gian** (7 ngày, 30 ngày, 3 tháng, 6 tháng, tùy chỉnh), **Sàn** (tất cả / từng sàn), **Gian hàng** (chọn một hoặc nhiều shop), **Ngành hàng**.
- [x] **DB-2** KPI cards: Tổng doanh thu, Tổng chi phí, Lợi nhuận ròng, Biên lợi nhuận, Tổng phí sàn, Lợi nhuận sau chính sách mới – kèm % tăng/giảm so với kỳ trước.
- [x] **DB-3** Biểu đồ doanh thu & lợi nhuận theo thời gian.
- [x] **DB-4** Biểu đồ so sánh doanh thu & lợi nhuận theo sàn.
- [x] **DB-5** Biểu đồ cơ cấu chi phí – **làm nổi bật khoản mục chiếm tỷ trọng lớn nhất**.
- [x] **DB-6** Khu vực tác động chính sách: chính sách vừa cập nhật, sàn, ngày hiệu lực, gian hàng & sản phẩm bị ảnh hưởng, mức thay đổi chi phí & lợi nhuận dự kiến.
- [x] **DB-7** Bảng hiệu suất SKU: SKU (tên + mã), Sàn/Shop, Doanh thu, Tổng chi phí, Lợi nhuận, Biên LN, Mức thay đổi LN, Trạng thái.
- [x] **DB-8** Trạng thái SKU: Giảm mạnh (giảm ≥10%) / Cần theo dõi (5–<10%) / Lưu ý (<5%) / **Nguy cơ thua lỗ** (LN ≤ 0, ưu tiên cao nhất) / Cải thiện (LN tăng); công thức Mức thay đổi LN = (LN sau − LN trước) / LN trước × 100%.
- [x] **DB-9** Danh sách chính sách mới nhất: tên, nền tảng, ngày cập nhật, ngày hiệu lực, trạng thái, đường dẫn nguồn chính thức; link sang Policy Hub.

## 3. NỘI DUNG 3 – Trang quản lý doanh nghiệp
- [x] **BIZ-1** Thông tin doanh nghiệp **mặc định khóa chỉnh sửa**; nút **“Chỉnh sửa thông tin”** → **nhập lại mật khẩu** để xác thực → mới được cập nhật.
- [x] **BIZ-2** Danh sách gian hàng: **STT | Mã shop | Sàn | File dữ liệu | Ngày tải lên gần nhất | Thao tác**.
- [x] **BIZ-3** **Thêm shop mới** (modal: chọn sàn, tên gian hàng\*, loại gian hàng, ngành hàng\* chọn nhiều, tải file dữ liệu tùy chọn, tải file mẫu).
- [x] **BIZ-4** File dữ liệu từng shop: **tải lên, xem, tải xuống, cập nhật, xóa**.

## 4. NỘI DUNG 4 – Quản lý SKU
- [x] **SKU-1** Bố cục: chọn **Sàn** (Tất cả sàn / Shopee / TikTok Shop / Lazada) + **Gian hàng** (Tất cả shop / shop cụ thể), ô tìm kiếm, bảng Mã SKU / Tên sản phẩm / Giá vốn / Tồn kho.
- [x] **SKU-2** Cách hoạt động: Tất cả sàn → SKU tổng hợp; chọn sàn → SKU thuộc các shop của sàn; chọn shop → SKU của riêng shop.
- [x] **SKU-3** Chức năng: tìm kiếm, lọc sàn, lọc shop, **tải file SKU**, **cập nhật dữ liệu**, **liên kết SKU** (đối chiếu sản phẩm giữa các gian hàng), **tải xuống** theo bộ lọc.
- [x] **SKU-4** Hai chế độ hiển thị: **Danh mục SKU tổng hợp** (mỗi sản phẩm 1 dòng) và **SKU theo gian hàng** (giá bán, tồn kho, mã trên sàn riêng từng shop).

## 5. NỘI DUNG – Thư viện chính sách (Policy Hub)
- [x] **LIB-1** Bảng phí cố định theo danh mục cấp 1: Shopee, Shopee Mall, TikTok Shop, TikTok Mall, Lazada, LazMall (+ ghi chú nguồn/ngày áp dụng).
- [x] **LIB-2** Phân loại phí: **Phí bắt buộc** (phí riêng theo ngành hàng/SKU; phí chung khi phát sinh đơn) và **Phí không bắt buộc** (gói dịch vụ, tiếp thị liên kết, ads…).
- [x] **LIB-3** Phí theo ngành hàng chi tiết tới **danh mục cấp 3** (VD `11424 Điện tử > Âm thanh > Âm thanh tại nhà > Dàn âm thanh tại gia 14,60%`) – tìm kiếm theo mã/tên.
- [x] **LIB-4** Biết chính sách **hiện tại / đang thay đổi / sắp thay đổi** và **ảnh hưởng tới SKU đang kinh doanh**.
- [x] **LIB-5** Tổng quan so sánh chính sách giữa các sàn theo **phí chung, phí dịch vụ, phí riêng ngành hàng**.

## 6. NỘI DUNG – Tính giá
- [x] **PRC-1** Bước 1 chọn sàn → Bước 2 chọn gian hàng (xổ xuống shop của sàn) → Bước 3 ngành hàng & chọn chính sách (**Chính sách hiện tại – Đang áp dụng** / **Chính sách sắp diễn ra – Còn N ngày**) → Bước 4 bảng tổng hợp SKU của shop.
- [x] **PRC-2** Cột theo sàn – **TikTok Shop**: phí giao dịch, phí hoa hồng (theo ngành), phí xử lý đơn 3.000đ, Affiliate/KOC (mặc định 0%, sửa được), Voucher Extra (Có/Không: MIN(DT×5%; 50.000đ)), Thuế GTGT 1%, Thuế TNCN 0,5%, LN sau thay đổi.
- [x] **PRC-3** **Shopee**: phí xử lý giao dịch 6%, phí cố định (theo ngành & loại shop Thường/Mall), phí hạ tầng 3.000đ/đơn, Affiliate, Voucher Xtra (5,5%, tối đa 50.000đ), PiShip 2.700đ/đơn, Thuế GTGT 1%, TNCN 0,5%.
- [x] **PRC-4** **Lazada**: phí xử lý đơn hàng, phí cố định (theo ngành & loại shop), phí hạ tầng 3.000đ/đơn.
- [x] **PRC-5** LN sau thay đổi = LN hiện tại − tổng phí phát sinh thêm + tổng phí được giảm.
- [x] **PRC-6** Xác nhận SKU: trạng thái Chưa xác nhận / Đã xác nhận; sửa phí tùy chọn; **sửa hàng loạt** SKU chưa xác nhận (không ảnh hưởng SKU đã xác nhận); xác nhận → khóa; lưu LN sau thay đổi sang giao diện 2.
- [x] **PRC-7** Giao diện 2 – Đề xuất giá bán mới: LN mục tiêu = LN thay đổi × (1 + tỷ lệ mong muốn); Giá đề xuất = (LN mục tiêu + tổng chi phí cố định) / (1 − tổng tỷ lệ phí theo giá bán).

## 7. NỘI DUNG – Mô phỏng
- [x] **SIM-1** Máy tính lợi nhuận/đơn kiểu adtek: chọn sàn, cửa hàng tiêu chuẩn / Mall, hộ cá nhân / công ty, danh mục; đặt hàng (giá bán, số mặt hàng/đơn, voucher, phí ship người mua trả); chi phí (giá vốn, đóng gói, ROAS, hoa hồng liên kết, tỷ lệ hoàn, chi phí đơn hoàn, chi phí khác, lãi mục tiêu); phí thị trường (phí cố định, phí giao dịch, phí mỗi đơn, thuế khấu trừ, Voucher Xtra, đặt lại mặc định).
- [x] **SIM-2** Kết quả: LN/đơn + % lãi, thanh cơ cấu, bảng chi tiết (doanh thu hàng hóa → thanh toán vào ví → LN/đơn), phí & thuế %, ROAS hòa vốn, chi QC tối đa để hòa vốn, giá hòa vốn, giá bán theo lãi mục tiêu, so sánh 3 sàn.
- [x] **SIM-3** Nút **Xác nhận**: quay về trang Tính giá, lưu dữ liệu mô phỏng cho SKU đó và chuyển trạng thái **đã xác nhận (khóa)**.

## 8. NEW – Role Admin (System Admin)
- [x] **ADM-0** Role admin: tài khoản admin riêng, chỉ admin vào được `/admin`; admin **không** truy cập dữ liệu kinh doanh/SKU của doanh nghiệp. Luồng: Đăng nhập → Dashboard → Quản lý chính sách → Tải file → AI phân tích & đối chiếu → Admin xác minh → Công bố → Ghi nhật ký.
- [x] **ADM-1** Trang 1 – Dashboard Admin: Tổng số sàn, Tổng chính sách, Chính sách cần cập nhật, Thay đổi sắp hiệu lực, Tổng doanh nghiệp, Yêu cầu hỗ trợ; Chính sách vừa cập nhật, Chính sách sắp có hiệu lực, Lịch sử hoạt động gần đây, Yêu cầu tính năng mới, Cảnh báo dữ liệu.
- [x] **ADM-2** Trang 2 – Quản lý chính sách: danh sách (STT, Tên, Sàn, Nhóm, Ngày hiệu lực, Trạng thái) + bộ lọc (sàn, nhóm, trạng thái Đang hiện hành / Sắp có hiệu lực / Hết hiệu lực, thời gian cập nhật); thao tác: xem chi tiết, tải file gốc, cập nhật phiên bản mới, xem lịch sử thay đổi, chuyển trạng thái / ngừng áp dụng.
- [x] **ADM-3** “+ Tải lên chính sách mới”: sàn, nhóm, tên tài liệu, file (PDF/DOCX/TXT), ngày công bố, ngày hiệu lực, nguồn tài liệu.
- [x] **ADM-4** AI phân tích & đối chiếu với phiên bản hiện hành cùng sàn + cùng nhóm → bảng Nội dung | Hiện tại | Mới | Kết quả (Tăng/Giảm/Không đổi/Thay đổi/Mới/Chưa xác định); **chưa có bản cũ → “Chưa đủ dữ liệu”**, không tự kết luận.
- [x] **ADM-5** Admin xem nội dung trích xuất, chỉnh sửa, xác nhận, **lưu nháp / công bố / từ chối** (sai nguồn); công bố → cập nhật biểu phí & thư viện cho mọi doanh nghiệp.
- [x] **ADM-6** Trang 3 – Doanh nghiệp: danh sách (Mã DN, Tên, Email đăng ký, Ngày tạo, Trạng thái) + lọc (tên/email, trạng thái, gói dịch vụ, thời gian đăng ký); chi tiết (thông tin, người đại diện, email, ngày tạo, gói & thời hạn, số người dùng, trạng thái, lịch sử hỗ trợ); **khóa / mở khóa** (tài khoản bị khóa không đăng nhập được); quản lý gói & thời hạn.
- [x] **ADM-7** Yêu cầu hỗ trợ: người dùng gửi (nhóm Tài khoản / Dữ liệu / Tính toán / Chính sách / Tính năng); admin tiếp nhận, phản hồi, chuyển bộ phận, cập nhật trạng thái.
- [x] **ADM-8** Trang 4 – Nhật ký hoạt động: lọc người thực hiện, loại hoạt động, phân hệ, thời gian, trạng thái; chi tiết (người, thời gian, loại, phân hệ, dữ liệu trước/sau, kết quả, lý do); ghi nhận đăng nhập/đăng xuất, thao tác chính sách, khóa/mở khóa, xử lý hỗ trợ, cấu hình.
