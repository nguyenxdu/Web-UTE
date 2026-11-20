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
        await _page.GotoAsync($"{BaseUrl}/#/{hash}");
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
        await _page.GotoAsync(BaseUrl);
        await _page.GetByRole(AriaRole.Button, new() { Name = "Đăng ký", Exact = true }).ClickAsync();
        await _page.FillAsync("#biz", "Công ty TNHH Thử Nghiệm UI");
        await _page.FillAsync("#uname", "Nguyễn Văn Kiểm");
        await _page.FillAsync("#email", email);
        await _page.FillAsync("#password", "secret12");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tạo tài khoản" }).ClickAsync();

        // ---- Onboarding B1: thông tin công ty ----
        await _page.WaitForURLAsync("**/#/onboarding/1");
        await _page.FillAsync("#co-code", "TUI");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();
        // B2: ngành hàng – thêm ngành, tăng shop
        await _page.WaitForURLAsync("**/#/onboarding/2");
        await Expect("TUI-NGA-SHO-001");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Thêm ngành hàng" }).ClickAsync();
        await Toast("Đã thêm ngành hàng NGC");
        await _page.Locator(".ind-card").Nth(2).GetByRole(AriaRole.Button, new() { Name = "Thêm shop" }).First.ClickAsync();
        await Expect("TUI-NGC-SHO-002");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();
        // B3: kết nối – chưa kết nối thì không cho qua
        await _page.WaitForURLAsync("**/#/onboarding/3");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();
        await Toast("Hãy kết nối gian hàng");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Kết nối tất cả bằng file mẫu" }).ClickAsync();
        await Expect("Đã kết nối");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();
        // B4: dữ liệu mẫu
        await _page.WaitForURLAsync("**/#/onboarding/4");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Dùng dữ liệu mẫu" }).ClickAsync();
        await Toast("Đã nạp dữ liệu mẫu");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();
        // B5: hoàn tất
        await _page.WaitForURLAsync("**/#/onboarding/5");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Vào Dashboard" }).ClickAsync(new() { Timeout = 20000 });

        // ---- Dashboard (M4) ----
        await _page.WaitForURLAsync("**/#/dashboard");
        await Expect("LN sau chính sách mới");
        await Expect("TikTok Shop tăng trưởng nhanh nhất");
        Assert.Equal(3, await _page.Locator("canvas").CountAsync());

        // ---- Doanh nghiệp & SKU ----
        await Visit("business", "Danh sách gian hàng (");
        await Visit("sku", "Danh mục sản phẩm (10)");
        // Upload CSV mới → thêm 1 SKU
        var csv = "platform,sku,ten_san_pham,nganh,gia_ban,gia_von,so_luong_ban\nShopee,NGA-UI-01,Áo UI test,NGA,150000,70000,50\n";
        await _page.SetInputFilesAsync("#file", new FilePayload { Name = "ui.csv", MimeType = "text/csv", Buffer = Encoding.UTF8.GetBytes(csv) });
        await Toast("Đã tải lên và chuẩn hóa ui.csv");
        await Expect("Danh mục sản phẩm (11)");
        await Expect("Áo UI test");

        // ---- Chính sách: so sánh + AI trích xuất + xác nhận áp dụng ----
        await Visit("policy", "Bảng so sánh theo tiêu chí");
        await Expect("Thấp nhất");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Thư viện chính sách" }).ClickAsync();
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
        Assert.Empty(_jsErrors.Where(e => !(e.Contains("401") && e.Contains("/api/auth/login"))));
    }

    [Fact]
    public async Task DemoButton_OpensDashboardWithSampleData()
    {
        await _page.GotoAsync(BaseUrl + "/#/login");
        await _page.GetByRole(AriaRole.Button, new() { Name = "Xem demo với dữ liệu mẫu" }).ClickAsync();
        await _page.WaitForURLAsync("**/#/dashboard");
        await Expect("Dữ liệu mô phỏng");
        await Expect("Hiệu quả SKU");
        Assert.Empty(_jsErrors);
    }
}
