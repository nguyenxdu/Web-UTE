using System.Text;
using Microsoft.Playwright;

namespace PlatformShock.UiTests;

/// <summary>
/// Kiểm thử giao diện end-to-end trên trình duyệt thật (Microsoft Edge có sẵn trên máy, chạy headless).
/// Cần ứng dụng đang chạy: mặc định http://localhost:5080 (đổi bằng biến môi trường PSAI_UI_URL).
///   dotnet run --project src/PlatformShock.Api --urls http://localhost:5080
///   dotnet test tests/PlatformShock.UiTests
/// </summary>
public class UiFlowTests : IAsyncLifetime
{
    static readonly string BaseUrl = Environment.GetEnvironmentVariable("PSAI_UI_URL") ?? "http://localhost:5080";
    IPlaywright _pw = null!;
    IBrowser _browser = null!;
    IPage _page = null!;
    readonly List<string> _jsErrors = [];

    public async Task InitializeAsync()
    {
        _pw = await Playwright.CreateAsync();
        _browser = await _pw.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
        _page = await _browser.NewPageAsync(new() { ViewportSize = new() { Width = 1400, Height = 900 } });
        _page.PageError += (_, e) => _jsErrors.Add("pageerror: " + e);
        _page.Console += (_, m) => { if (m.Type == "error") _jsErrors.Add($"console: {m.Text} @ {m.Location}"); };
        _page.RequestFailed += (_, r) => _jsErrors.Add("requestfailed: " + r.Url);
        _page.Response += (_, r) => { if (r.Status >= 400) _jsErrors.Add($"http {r.Status}: {r.Request.Method} {r.Url}"); };
        _page.Dialog += async (_, d) => await d.AcceptAsync(); // đồng ý mọi hộp confirm()
        _page.SetDefaultTimeout(15000);
    }

    public async Task DisposeAsync()
    {
        await _browser.DisposeAsync();
        _pw.Dispose();
    }

    /// <summary>Điều hướng tới một trang và chờ nội dung đặc trưng xuất hiện, không có hộp lỗi.</summary>
    async Task Visit(string hash, string expectText)
    {
        await _page.GotoAsync($"{BaseUrl}/#/{hash}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 45000 });
        await Expect(expectText);
    }

    async Task Expect(string text)
    {
        try { await _page.GetByText(text).First.WaitForAsync(); }
        catch (TimeoutException)
        {
            // Lưu ảnh màn hình + lỗi JS để chẩn đoán
            var shot = Path.Combine(Path.GetTempPath(), $"psai-ui-fail-{DateTime.Now:HHmmss}.png");
            await _page.ScreenshotAsync(new() { Path = shot, FullPage = true });
            throw new TimeoutException($"Không thấy \"{text}\" tại {_page.Url}. Ảnh: {shot}. Lỗi JS: {string.Join(" | ", _jsErrors)}");
        }
        Assert.Equal(0, await _page.GetByRole(AriaRole.Button, new() { Name = "Thử lại" }).CountAsync());
    }

    async Task Toast(string contains) =>
        await _page.Locator("#toast.show").Filter(new() { HasText = contains }).WaitForAsync();

    [Fact]
    public async Task FullUserJourney_RegisterOnboardAnalyseDecide()
    {
        var email = $"ui{Guid.NewGuid():N}@shop.vn";

        // ---- Đăng ký (M1) ----
        await _page.GotoAsync(BaseUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 45000 });
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đăng ký", Exact = true }).ClickAsync();
        await _page.FillAsync("#biz", "Công ty TNHH Thử Nghiệm UI");
        await _page.FillAsync("#uname", "Nguyễn Văn Kiểm");
        await _page.FillAsync("#email", email);
        await _page.FillAsync("#password", "secret12");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tạo tài khoản" }).ClickAsync();

        // ---- Onboarding B1: thông tin công ty (loại hình kinh doanh bắt buộc) ----
        await _page.WaitForURLAsync("**/#/onboarding/1");
        await Expect("Trường bắt buộc");
        await _page.FillAsync("#co-code", "TUI");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();
        await Toast("Vui lòng chọn loại hình kinh doanh");
        await _page.SelectOptionAsync("#co-type", "Công ty TNHH");
        await _page.FillAsync("#co-rep", "Nguyễn Văn Kiểm");
        await _page.FillAsync("#co-phone", "0901234567");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();

        // B2: thông tin kinh doanh – chọn sàn, số shop, loại shop, tên, nhiều ngành hàng
        await _page.WaitForURLAsync("**/#/onboarding/2");
        await _page.GetByLabel("Chọn sàn Shopee").CheckAsync();
        await _page.GetByLabel("Số lượng shop Shopee").SelectOptionAsync("2");
        await Expect("TUI-SHO-002");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Thêm sàn khác" }).ClickAsync(); // thêm TikTok Shop
        await Expect("TUI-TTK-001");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();
        await Toast("chưa chọn ngành hàng");
        for (var i = 0; i < 3; i++)
        {
            await _page.GetByLabel("Tên shop").Nth(i).FillAsync($"TUI shop {i + 1}");
            var ms = _page.Locator(".ms").Nth(i);
            await ms.Locator("summary").ClickAsync();
            await ms.GetByLabel(i == 1 ? "Mỹ phẩm" : "Thời trang", new() { Exact = true }).CheckAsync();
            await ms.Locator("summary").ClickAsync();
        }
        await _page.GetByLabel("Loại shop").Nth(1).SelectOptionAsync("mall");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();

        // B3: nhập dữ liệu theo từng shop – chưa có dữ liệu thì không cho qua
        await _page.WaitForURLAsync("**/#/onboarding/3");
        await Expect("TUI-TTK-001");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();
        await Toast("Hãy tải lên dữ liệu gian hàng");
        var shopCsv = "sku,ten_san_pham,gia_ban,gia_von,so_luong_ban\nNGA-OB-01,Áo onboarding,150000,70000,30\n";
        await _page.GetByLabel("Tải file TUI-SHO-001").SetInputFilesAsync(new FilePayload { Name = "shop1.csv", MimeType = "text/csv", Buffer = Encoding.UTF8.GetBytes(shopCsv) });
        await Toast("Đã tải dữ liệu TUI-SHO-001: 1 SKU");
        await Expect("shop1.csv · 1 SKU");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Dùng dữ liệu mẫu" }).ClickAsync();
        await Toast("Đã nạp dữ liệu mẫu");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();
        // B4: hoàn tất
        await _page.WaitForURLAsync("**/#/onboarding/4");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Vào Dashboard" }).ClickAsync(new() { Timeout = 20000 });

        // ---- Dashboard (M4) ----
        await _page.WaitForURLAsync("**/#/dashboard");
        await Expect("LN sau chính sách mới");
        await Expect("TikTok Shop tăng trưởng nhanh nhất");
        Assert.Equal(3, await _page.Locator("canvas").CountAsync());
        await Expect("Khoản chiếm tỷ trọng lớn nhất");
        await Expect("Top SKU cần chú ý");
        await Expect("Danh sách chính sách mới nhất");
        // Bộ lọc: sàn → gian hàng, thời gian 3 tháng, tùy chỉnh
        await _page.SelectOptionAsync("#d-plat", "SHO");
        await Expect("Tác động từ chính sách mới");
        await _page.Locator("#d-shops summary").ClickAsync();
        await _page.Locator("#d-shops").GetByText("TUI-SHO-002 · TUI shop 2").ClickAsync();
        await _page.Locator("#d-shops").GetByRole(AriaRole.Button, new() { Name = "Áp dụng" }).ClickAsync();
        await Expect("TUI-SHO-002");
        await _page.SelectOptionAsync("#d-period", "3m");
        await Expect("× 3");
        await _page.SelectOptionAsync("#d-period", "custom");
        await _page.GetByLabel("Từ ngày").WaitForAsync();
        await _page.SelectOptionAsync("#d-plat", "ALL");
        await _page.SelectOptionAsync("#d-period", "30d");

        // ---- Doanh nghiệp & SKU ----
        // Quản lý doanh nghiệp: thông tin bị khóa → nhập lại mật khẩu → sửa → lưu → khóa lại
        await Visit("business", "Danh sách gian hàng (3)");
        Assert.True(await _page.Locator("#co-name").IsDisabledAsync());
        await _page.GetByRole(AriaRole.Button, new() { Name = "Chỉnh sửa thông tin" }).ClickAsync();
        await _page.FillAsync("#re-pwd", "sai-mat-khau");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Xác thực" }).ClickAsync();
        await Toast("Mật khẩu không đúng");
        await _page.FillAsync("#re-pwd", "secret12");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Xác thực" }).ClickAsync();
        await Toast("Đã xác thực");
        Assert.False(await _page.Locator("#co-name").IsDisabledAsync());
        await _page.FillAsync("#co-rep", "Người Đại Diện Mới");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Lưu thông tin" }).ClickAsync();
        await Toast("Đã lưu thông tin doanh nghiệp");
        Assert.True(await _page.Locator("#co-name").IsDisabledAsync());
        Assert.Equal("Người Đại Diện Mới", await _page.InputValueAsync("#co-rep"));

        // Thêm shop mới kèm file dữ liệu → xem dữ liệu → xóa file
        await _page.GetByRole(AriaRole.Button, new() { Name = "Thêm shop mới" }).ClickAsync();
        await _page.GetByLabel("Sàn Lazada").CheckAsync();
        await _page.FillAsync("#m-name", "TUI LazMall");
        await _page.Locator(".modal .ms summary").ClickAsync();
        await _page.Locator(".modal .ms").GetByLabel("Thời trang", new() { Exact = true }).CheckAsync();
        var lazCsv = "sku,ten_san_pham,gia_ban,gia_von,so_luong_ban\nNGA-BIZ-01,Áo LazMall,199000,90000,12\n";
        await _page.GetByLabel("File dữ liệu gian hàng").SetInputFilesAsync(new FilePayload { Name = "laz.csv", MimeType = "text/csv", Buffer = Encoding.UTF8.GetBytes(lazCsv) });
        await _page.GetByRole(AriaRole.Button, new() { Name = "Thêm gian hàng" }).ClickAsync();
        await Toast("Đã thêm gian hàng TUI-LAZ-001 · đã tải 1 SKU");
        await Expect("Danh sách gian hàng (4)");
        await _page.GetByLabel("Xem dữ liệu TUI-LAZ-001").ClickAsync();
        await Expect("Áo LazMall");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đóng" }).ClickAsync();
        await _page.GetByLabel("Xóa file TUI-LAZ-001").ClickAsync();
        await Toast("Đã xóa file dữ liệu TUI-LAZ-001");

        // Quản lý SKU: lọc sàn → shop, 2 chế độ hiển thị, liên kết SKU giữa các gian hàng
        await Visit("sku", "Danh mục sản phẩm (10)");
        await _page.SelectOptionAsync("#sku-plat", "SHO");
        await _page.Locator("#sku-shop").SelectOptionAsync(new SelectOptionValue { Label = "TUI-SHO-002 · TUI shop 2" });
        await Expect("Danh mục sản phẩm (5)");
        await _page.GetByRole(AriaRole.Button, new() { Name = "SKU theo gian hàng" }).ClickAsync();
        await Expect("Giá bán (shop)");
        await _page.GetByLabel("Liên kết NGB-SRM-01").ClickAsync();
        await Expect("đối chiếu sản phẩm giữa các gian hàng");
        await _page.Locator("#l-shop").SelectOptionAsync(new SelectOptionValue { Label = "TUI-SHO-001 · TUI shop 1" });
        await _page.FillAsync("#l-psku", "SHP-UI-01");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Lưu liên kết" }).ClickAsync();
        await Toast("Đã liên kết SKU với gian hàng");
        await Expect("SHP-UI-01");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đóng" }).ClickAsync();
        await _page.SelectOptionAsync("#sku-plat", "ALL");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Danh mục SKU tổng hợp" }).ClickAsync();
        await Expect("Danh mục sản phẩm (10)");
        // Upload CSV mới → thêm 1 SKU
        var csv = "platform,sku,ten_san_pham,nganh,gia_ban,gia_von,so_luong_ban\nShopee,NGA-UI-01,Áo UI test,NGA,150000,70000,50\n";
        await _page.SetInputFilesAsync("#file", new FilePayload { Name = "ui.csv", MimeType = "text/csv", Buffer = Encoding.UTF8.GetBytes(csv) });
        await Toast("Đã tải lên và chuẩn hóa ui.csv");
        await Expect("Danh mục sản phẩm (11)");
        await Expect("Áo UI test");

        // ---- Chính sách: so sánh + AI trích xuất + xác nhận áp dụng ----
        // Thư viện chính sách: tổng quan 3 nhóm phí → phí theo ngành (tra cứu cấp 3) → thay đổi & ảnh hưởng → so sánh chi tiết
        // ---- Tính giá: sàn → shop → chính sách sắp diễn ra → sửa hàng loạt / xác nhận → đề xuất giá ----
        await Visit("pricing", "Chính sách sắp diễn ra");
        await Expect("Còn ");
        await _page.Locator("#pr-shop").SelectOptionAsync(new SelectOptionValue { Label = "TUI-SHO-002 · TUI shop 2 (Mall)" });
        await Expect("Bước 4. Bảng tổng hợp SKU (5)");
        Assert.True(await _page.Locator("th", new() { HasText = "PiShip" }).IsVisibleAsync());
        await _page.GetByLabel("Chọn tất cả SKU chưa xác nhận").CheckAsync();
        await _page.Locator("#pr-n").Filter(new() { HasText = "5" }).WaitForAsync();
        await _page.FillAsync("#pr-aff", "2");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Áp dụng cho SKU chưa xác nhận" }).ClickAsync();
        await Toast("Đã cập nhật 5 SKU");
        await _page.GetByLabel("Xác nhận NGB-SRM-01").ClickAsync();
        await Toast("Đã xác nhận 1 SKU");
        await _page.GetByLabel("Chọn tất cả SKU chưa xác nhận").CheckAsync();
        await _page.Locator("#pr-n").Filter(new() { HasText = "4" }).WaitForAsync();
        await _page.SelectOptionAsync("#pr-vou", "yes");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Áp dụng cho SKU chưa xác nhận" }).ClickAsync();
        await Toast("Đã cập nhật 4 SKU");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Giao diện 2 – Đề xuất giá bán mới" }).ClickAsync();
        await Expect("Đề xuất giá bán mới (1 SKU đã xác nhận)");
        await _page.GetByLabel("Tỷ lệ mong muốn NGB-SRM-01").FillAsync("3");
        await _page.GetByLabel("Tỷ lệ mong muốn NGB-SRM-01").DispatchEventAsync("change");
        await _page.Locator("td b").Filter(new() { HasTextRegex = new System.Text.RegularExpressions.Regex("đ$") }).Last.WaitForAsync();
        await Expect("(+");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Giao diện 1 – Tính phí & xác nhận SKU" }).ClickAsync();

        // ---- Mô phỏng SKU từ trang Tính giá → Xác nhận → lưu về Tính giá, SKU khóa ----
        await _page.GetByLabel("Mô phỏng NGB-KCN-03").ClickAsync();
        await _page.WaitForURLAsync("**/#/feesim");
        await Expect("Đang mô phỏng cho");
        await Expect("So sánh các sàn thương mại điện tử");
        await _page.FillAsync("#fs-roas", "10");
        await _page.Locator("#fs-roas").DispatchEventAsync("change");
        await Expect("ROAS 10");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Xác nhận mô phỏng này" }).ClickAsync();
        await _page.WaitForURLAsync("**/#/pricing");
        await Toast("Đã lưu mô phỏng cho NGB-KCN-03");
        await Expect("từ mô phỏng");
        // Mô phỏng tự do: đổi sàn / danh mục
        await Visit("feesim", "Lợi nhuận trên mỗi đơn hàng");
        await _page.SelectOptionAsync("#fs-cat", "Sách và văn phòng phẩm");
        await Expect("Phí cố định / hoa hồng (16,0%)");

        await Visit("policy", "Phí chung khi đơn hàng phát sinh");
        await Expect("Phí dịch vụ (không bắt buộc)");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Phí theo ngành hàng" }).ClickAsync();
        await Expect("Phí cố định theo danh mục sản phẩm");
        await _page.FillAsync("#cat-q", "11424");
        await _page.Locator("#cat-q").DispatchEventAsync("change");
        await Expect("Điện tử > Âm thanh > Âm thanh tại nhà > Dàn âm thanh tại gia");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Thay đổi & ảnh hưởng" }).ClickAsync();
        await Expect("Chính sách đang và sắp thay đổi");
        await _page.GetByRole(AriaRole.Button, new() { Name = "So sánh chi tiết" }).ClickAsync();
        await Expect("Bảng so sánh theo tiêu chí");
        await Expect("Thấp nhất");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Văn bản chính sách" }).ClickAsync();
        await Expect("P-SHO-2611");
        await _page.FillAsync("#pol-text", "Lazada thông báo tăng phí cố định ngành Thời trang từ 9% lên 11%, áp dụng từ ngày 01/02/2027.");
        await _page.GetByRole(AriaRole.Button, new() { Name = "AI đọc văn bản" }).ClickAsync();
        await Expect("Độ tin cậy 100%");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Xác nhận & áp dụng vào tính toán" }).ClickAsync();
        await Toast("Đã áp dụng P-LAZ-2702");
        await Expect("P-LAZ-2702");

        // ---- Phân tích lợi nhuận (TN2, TN3) ----
        await Visit("profit", "Bảng tác động chính sách tới từng SKU");
        Assert.True(await _page.Locator("table.t tr").CountAsync() > 20);
        await _page.GetByRole(AriaRole.Button, new() { Name = "So sánh lợi nhuận đa sàn (TN3)" }).ClickAsync();
        await Expect("So sánh cùng SKU trên 3 sàn");
        await Expect("Lợi nhuận ròng/đơn");

        // ---- Mô phỏng → chọn kịch bản → thêm vào đề xuất ----
        await Visit("simulate", "AI đề xuất");
        await _page.Locator(".scn").Nth(1).ClickAsync();
        await Expect("các bước tiếp theo");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Thêm vào đề xuất" }).ClickAsync();
        await Toast("Đã thêm vào danh sách đề xuất");
        await _page.WaitForURLAsync("**/#/report");
        await Expect("Đề xuất bạn đã chọn từ mô phỏng");

        // ---- Báo cáo: chấp nhận đề xuất AI ----
        await _page.GetByRole(AriaRole.Button, new() { Name = "Chấp nhận" }).First.ClickAsync();
        await Toast("Đã ghi nhận: Chấp nhận");
        await Expect("Đã chấp nhận");
        // Theo dõi hiệu quả: nhập số thực tế tuần 6
        await _page.GetByRole(AriaRole.Button, new() { Name = "Theo dõi hiệu quả" }).ClickAsync();
        await Expect("Nhập kết quả thực tế");
        await _page.GetByLabel("LN thực tế Tuần 6").FillAsync("71");
        await _page.GetByLabel("LN thực tế Tuần 6").DispatchEventAsync("change");
        await Toast("Đã cập nhật tuần 6");

        // ---- Phân bổ, cảnh báo ----
        await Visit("allocate", "Đề xuất phân bổ theo SKU");
        await Visit("alerts", "Thông báo (");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đánh dấu đã đọc tất cả" }).ClickAsync();
        await _page.Locator(".notif.unread").First.WaitForAsync(new() { State = WaitForSelectorState.Detached });

        // ---- Trợ lý AI ----
        await Visit("assistant", "Xin chào");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Nên ưu tiên bán sàn nào?" }).ClickAsync();
        await Expect("thứ tự ưu tiên");

        // ---- Yêu cầu hỗ trợ gửi Admin ----
        await Visit("support", "Gửi yêu cầu mới");
        await _page.SelectOptionAsync("#sup-cat", "feature");
        await _page.FillAsync("#sup-title", "Đề xuất từ kiểm thử UI");
        await _page.FillAsync("#sup-content", "Thêm báo cáo PDF");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Gửi yêu cầu" }).ClickAsync();
        await Toast("Đã gửi yêu cầu hỗ trợ");
        await Expect("Yêu cầu của bạn (1)");

        // ---- Lịch sử ----
        await Visit("history", "Lịch sử chính sách");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Hoạt động tài khoản" }).ClickAsync();
        await Expect("Dùng dữ liệu mẫu");

        // ---- Đăng xuất → đăng nhập lại ----
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đăng xuất" }).ClickAsync();
        await Expect("Chào mừng trở lại");
        await _page.FillAsync("#email", email);
        await _page.FillAsync("#password", "sai-mat-khau");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đăng nhập", Exact = true }).Last.ClickAsync();
        await Toast("Email hoặc mật khẩu không đúng");
        await _page.FillAsync("#password", "secret12");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đăng nhập", Exact = true }).Last.ClickAsync();
        await _page.WaitForURLAsync("**/#/dashboard");
        await Expect("Lợi nhuận ròng");

        // 401 của lần cố tình nhập sai mật khẩu là kỳ vọng; ngoài ra không được có lỗi JS/HTTP nào
        // (và 403 của lần cố tình nhập sai mật khẩu khi mở khóa thông tin doanh nghiệp)
        static bool Expected(string e) =>
            (e.Contains("/api/auth/login") && (e.Contains("401") || e.StartsWith("console: Failed to load resource"))) ||
            (e.Contains("/api/auth/verify-password") && (e.Contains("403") || e.StartsWith("console: Failed to load resource")));
        Assert.DoesNotContain(_jsErrors, e => !Expected(e));
    }

    [Fact]
    public async Task AdminJourney_DashboardPolicyUploadPublish_CompaniesSupport_Logs()
    {
        await _page.GotoAsync(BaseUrl + "/#/login", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 45000 });
        await _page.FillAsync("#email", "admin@platformshock.ai");
        await _page.FillAsync("#password", "admin123");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đăng nhập", Exact = true }).Last.ClickAsync();
        await _page.WaitForURLAsync("**/#/admin");
        await Expect("Tổng doanh nghiệp");
        await Expect("Cảnh báo dữ liệu");
        await Expect("Yêu cầu tính năng mới");
        // Admin không vào được trang kinh doanh
        await _page.GotoAsync(BaseUrl + "/#/sku", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 45000 });
        await _page.WaitForURLAsync("**/#/admin");

        // Trang 2: bản nháp chưa đủ dữ liệu → tải lên chính sách mới → AI đối chiếu → công bố
        await _page.GetByRole(AriaRole.Link, new() { Name = "Quản lý chính sách" }).ClickAsync();
        await Expect("Danh sách chính sách");
        await _page.GetByLabel("Xem chi tiết CS-LAZ-2702").ClickAsync();
        await Expect("Chưa đủ dữ liệu để đối chiếu");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đóng" }).ClickAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tải lên chính sách mới" }).ClickAsync();
        await _page.SelectOptionAsync("#apu-plat", "TTK");
        await _page.SelectOptionAsync("#apu-group", "Phí thanh toán");
        await _page.FillAsync("#apu-name", "TikTok điều chỉnh phí giao dịch 2027");
        await _page.FillAsync("#apu-src", "https://seller-vn.tiktok.com/university/");
        await _page.GetByLabel("File chính sách").SetInputFilesAsync(new FilePayload { Name = "tiktok.txt", MimeType = "text/plain",
            Buffer = Encoding.UTF8.GetBytes("TikTok Shop điều chỉnh phí xử lý giao dịch từ 5% lên 6%, áp dụng từ ngày 01/03/2027.") });
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tải lên & AI phân tích" }).ClickAsync();
        await Toast("AI đã phân tích tài liệu");
        Assert.Equal("Tăng", await _page.GetByLabel("Kết quả Mức phí").InputValueAsync());
        await _page.GetByRole(AriaRole.Button, new() { Name = "Công bố chính sách" }).ClickAsync();
        await Toast("Đã công bố");

        // Trang 3: tìm doanh nghiệp theo email → chi tiết; xử lý yêu cầu hỗ trợ
        await _page.GetByRole(AriaRole.Link, new() { Name = "Người dùng & doanh nghiệp" }).ClickAsync();
        await Expect("Danh sách doanh nghiệp (");
        await _page.FillAsync("#ac-q", "demo@platformshock.ai");
        await _page.Locator("#ac-q").DispatchEventAsync("change");
        await Expect("Danh sách doanh nghiệp (1)");
        await _page.Locator("button[aria-label^='Chi tiết DN']").First.ClickAsync();
        await Expect("Lịch sử yêu cầu hỗ trợ");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đóng" }).ClickAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Yêu cầu hỗ trợ" }).ClickAsync();
        await _page.Locator("button[aria-label^='Xử lý yêu cầu']").First.ClickAsync();
        await _page.FillAsync("#asp-resp", "Đã tiếp nhận, đang xử lý");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Lưu & phản hồi" }).ClickAsync();
        await Toast("Đã cập nhật yêu cầu hỗ trợ");

        // Trang 4: nhật ký có thao tác công bố, xem dữ liệu trước/sau
        await _page.GetByRole(AriaRole.Link, new() { Name = "Nhật ký hoạt động" }).ClickAsync();
        await _page.Locator("td", new() { HasText = "Công bố chính sách" }).First.WaitForAsync();
        await _page.Locator("button[aria-label^='Chi tiết nhật ký']").First.ClickAsync();
        await Expect("Dữ liệu trước khi thay đổi");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đóng" }).ClickAsync();
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đăng xuất" }).ClickAsync();
        await Expect("Chào mừng trở lại");
        Assert.Empty(_jsErrors);
    }

    [Fact]
    public async Task DemoButton_OpensDashboardWithSampleData()
    {
        await _page.GotoAsync(BaseUrl + "/#/login", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 45000 });
        await _page.GetByRole(AriaRole.Button, new() { Name = "Xem demo với dữ liệu mẫu" }).ClickAsync();
        await _page.WaitForURLAsync("**/#/dashboard");
        await Expect("Dữ liệu mô phỏng");
        await Expect("Top SKU cần chú ý");
        await Expect("Tiêu chí trạng thái");
        Assert.Empty(_jsErrors);
    }
}
