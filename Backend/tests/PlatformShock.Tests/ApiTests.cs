using PlatformShock.Api.Services.Analysis;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PlatformShock.Tests;

/// <summary>
/// Chạy API thật trong bộ nhớ trên PostgreSQL thật: mỗi lớp test dùng một database tạm riêng, xóa khi xong.
/// Máy chủ Postgres lấy từ biến môi trường PSAI_TEST_PG (mặc định localhost, postgres/postgres).
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    static readonly string PgServer = Environment.GetEnvironmentVariable("PSAI_TEST_PG")
                                      ?? "Host=localhost;Port=5432;Username=postgres;Password=postgres";
    readonly string _dbName = $"psai_test_{Guid.NewGuid():N}";
    string SqlitePath => Path.Combine(Path.GetTempPath(), _dbName + ".db");

    /// <summary>
    /// Có Postgres → test trên Postgres thật. Không kết nối được (hoặc PSAI_TEST_DB=sqlite) → SQLite file tạm,
    /// để máy không cài Postgres vẫn chạy được toàn bộ test API.
    /// </summary>
    public static readonly bool UsePostgres = Environment.GetEnvironmentVariable("PSAI_TEST_DB") != "sqlite" && CanConnect();

    static bool CanConnect()
    {
        try
        {
            using var conn = new Npgsql.NpgsqlConnection($"{PgServer};Database=postgres;Timeout=3");
            conn.Open();
            return true;
        }
        catch (Exception) { return false; }
    }

    protected override void ConfigureWebHost(IWebHostBuilder b)
    {
        b.UseEnvironment("Testing");
        if (UsePostgres) b.UseSetting("ConnectionStrings:Default", $"{PgServer};Database={_dbName}");
        else
        {
            b.UseSetting("Database:Provider", "sqlite");
            b.UseSetting("ConnectionStrings:Default", $"Data Source={SqlitePath};Pooling=False");
        }
        b.UseSetting("Auth:JwtKey", "test-key-0123456789-0123456789-0123456789");
        b.UseSetting("RateLimit:AuthPerMinute", "1000");
        b.UseSetting("Frontend:Path", "../../..");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!UsePostgres)
        {
            try { File.Delete(SqlitePath); } catch (IOException) { /* file còn bị giữ – để OS dọn thư mục tạm */ }
            return;
        }
        Npgsql.NpgsqlConnection.ClearAllPools();
        using var conn = new Npgsql.NpgsqlConnection($"{PgServer};Database=postgres");
        conn.Open();
        using var cmd = new Npgsql.NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_dbName}\" WITH (FORCE)", conn);
        cmd.ExecuteNonQuery();
    }
}

/// <summary>
/// Kiểm thử end-to-end theo đúng flow website (Giai đoạn 1 → 5).
/// </summary>
public class ApiTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {body}");
        return body.Length == 0 ? default : JsonDocument.Parse(body).RootElement;
    }

    async Task<HttpClient> Register(string? email = null, string company = "Công ty TNHH Gấu Bông XYZ")
    {
        var c = f.CreateClient();
        var r = await c.PostAsJsonAsync("/api/auth/register", new { email = email ?? $"u{Guid.NewGuid():N}@shop.vn", password = "secret12", companyName = company });
        var token = (await Json(r)).GetProperty("token").GetString();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    async Task<HttpClient> Demo()
    {
        var c = f.CreateClient();
        var token = (await Json(await c.PostAsync("/api/auth/demo", null))).GetProperty("token").GetString();
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    // ---------------- Giai đoạn 1: tài khoản ----------------

    [Fact]
    public async Task Auth_RegisterLoginAndErrors()
    {
        var c = f.CreateClient();
        var email = $"a{Guid.NewGuid():N}@shop.vn";
        await Json(await c.PostAsJsonAsync("/api/auth/register", new { email, password = "secret12", companyName = "ABC" }));

        var dup = await c.PostAsJsonAsync("/api/auth/register", new { email, password = "secret12", companyName = "ABC" });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        var bad = await c.PostAsJsonAsync("/api/auth/login", new { email, password = "wrongpass" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);

        var ok = await Json(await c.PostAsJsonAsync("/api/auth/login", new { email = email.ToUpperInvariant(), password = "secret12" }));
        Assert.False(ok.GetProperty("onboarded").GetBoolean());

        // Validation: email sai, mật khẩu ngắn, thiếu tên doanh nghiệp
        var invalid = await c.PostAsJsonAsync("/api/auth/register", new { email = "abc", password = "123", companyName = "" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        // Google chưa cấu hình → 501
        var g = await c.PostAsJsonAsync("/api/auth/google", new { idToken = "x" });
        Assert.Equal(HttpStatusCode.NotImplemented, g.StatusCode);
    }

    [Fact]
    public async Task Protected_RequiresToken()
    {
        var c = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/analysis/dashboard")).StatusCode);
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid.token.value");
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/skus")).StatusCode);
    }

    [Fact]
    public async Task Onboarding_FullFlow_WithStepValidation()
    {
        var c = await Register();
        var me = await Json(await c.GetAsync("/api/auth/me"));
        // Mã công ty gợi ý từ tên: bỏ "Công ty TNHH" và từ có dấu → "XYZ"
        Assert.Equal("XYZ", me.GetProperty("company").GetProperty("code").GetString());

        // Chưa có shop + chưa có dữ liệu → không cho hoàn tất
        var early = await c.PutAsJsonAsync("/api/company/onboarding", new { onboarded = true });
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);
        Assert.Contains("gian hàng", await early.Content.ReadAsStringAsync());

        // Bước 1: thông tin công ty (tên*, mã*, loại hình*, MST/liên hệ không bắt buộc)
        var co = await Json(await c.PutAsJsonAsync("/api/company", new
        {
            name = "Gấu Bông XYZ", code = "xyz", businessType = "Công ty TNHH", taxCode = "", representative = "Trần Văn A",
            phone = "0901 234 567", contactEmail = "lienhe@xyz.vn",
        }));
        Assert.Equal("XYZ", co.GetProperty("code").GetString());
        Assert.Equal("Trần Văn A", co.GetProperty("representative").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/company", new { name = "X", code = "QUÁ-DÀI-1234" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/company", new { name = "X", code = "XYZ", businessType = "Không có" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/company", new { name = "X", code = "XYZ", contactEmail = "sai-email" })).StatusCode);
        var opts = await Json(await c.GetAsync("/api/company/options"));
        Assert.Contains(opts.GetProperty("categories").EnumerateArray(), x => x.GetString() == "Vẻ đẹp");

        // Bước 2: chọn sàn → số shop → mỗi shop: loại (mall/thường), tên, nhiều ngành; ngành mới theo tên được tạo tự động
        var shops = await Json(await c.PutAsJsonAsync("/api/company/shops", new
        {
            shops = new object[]
            {
                new { platform = "SHO", name = "XYZ Shopee 1", type = "normal", industries = new[] { "NGA", "Mỹ phẩm" } },
                new { platform = "SHO", name = "XYZ Mall", type = "mall", isNew = true, industries = new[] { "Đồ chơi trẻ em" } },
                new { platform = "TTK", name = "XYZ TikTok", type = "normal", industries = new[] { "NGB" } },
            },
        }));
        var list = shops.EnumerateArray().ToList();
        Assert.Equal(["XYZ-SHO-001", "XYZ-SHO-002", "XYZ-TTK-001"], list.Select(s => s.GetProperty("code").GetString()!).ToArray());
        Assert.Equal(["NGA", "NGB"], list[0].GetProperty("industries").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.Equal("NGC", list[1].GetProperty("industries")[0].GetString()); // "Đồ chơi trẻ em" → ngành mới NGC
        Assert.Equal("mall", list[1].GetProperty("type").GetString());
        // Shop thiếu ngành / sàn sai → 400
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/company/shops", new { shops = new[] { new { platform = "SHO", industries = Array.Empty<string>() } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/company/shops", new { shops = new[] { new { platform = "AMZ", industries = new[] { "NGA" } } } })).StatusCode);

        // Sửa lại: giữ shop 1 (theo id), bỏ shop Mall, thêm Lazada → mã STT không bị trùng
        var id1 = list[0].GetProperty("id").GetInt32();
        shops = await Json(await c.PutAsJsonAsync("/api/company/shops", new
        {
            shops = new object[]
            {
                new { id = id1, platform = "SHO", name = "XYZ Shopee chính", type = "normal", industries = new[] { "NGA" } },
                new { id = list[2].GetProperty("id").GetInt32(), platform = "TTK", name = "XYZ TikTok", industries = new[] { "NGB" } },
                new { platform = "LAZ", name = "XYZ Lazada", type = "mall", industries = new[] { "NGA", "NGB" } },
            },
        }));
        list = shops.EnumerateArray().ToList();
        Assert.Equal(["XYZ-SHO-001", "XYZ-TTK-001", "XYZ-LAZ-001"], list.Select(s => s.GetProperty("code").GetString()!).ToArray());
        Assert.Equal(id1, list[0].GetProperty("id").GetInt32());

        // Bước 3: dữ liệu mẫu → SKU được phân bổ vào shop → hoàn tất
        var sample = await Json(await c.PostAsync("/api/data/sample", null));
        Assert.Equal(10, sample.GetProperty("skus").GetInt32());
        shops = await Json(await c.GetAsync("/api/company/shops"));
        Assert.All(shops.EnumerateArray(), s => Assert.True(s.GetProperty("dataSkus").GetInt32() > 0));
        var done = await Json(await c.PutAsJsonAsync("/api/company/onboarding", new { onboarded = true }));
        Assert.True(done.GetProperty("onboarded").GetBoolean());
    }

    [Fact]
    public async Task Business_LockedInfoRequiresPassword_AndShopManagement()
    {
        var c = await Register(company: "Công ty KHOA");
        await Json(await c.PutAsJsonAsync("/api/company/shops", new { shops = new[] { new { platform = "SHO", name = "KHOA 1", industries = new[] { "NGA" } } } }));
        await Json(await c.PostAsync("/api/data/sample", null));
        await Json(await c.PutAsJsonAsync("/api/company", new { name = "Khóa", code = "KHOA", businessType = "Công ty TNHH" }));
        await Json(await c.PutAsJsonAsync("/api/company/onboarding", new { onboarded = true }));

        // Sau onboarding: thông tin bị khóa – thiếu/sai mật khẩu → 403
        var body = new { name = "Khóa mới", code = "KHOA", businessType = "Công ty TNHH", password = (string?)null };
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync("/api/company", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync("/api/company", body with { password = "sai" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync("/api/auth/verify-password", new { password = "sai" })).StatusCode);
        Assert.True((await Json(await c.PostAsJsonAsync("/api/auth/verify-password", new { password = "secret12" }))).GetProperty("verified").GetBoolean());
        var ok = await Json(await c.PutAsJsonAsync("/api/company", body with { password = "secret12" }));
        Assert.Equal("Khóa mới", ok.GetProperty("name").GetString());
        Assert.True((await Json(await c.GetAsync("/api/auth/me"))).GetProperty("hasPassword").GetBoolean());

        // Thêm shop mới (tên bắt buộc), sửa, xóa
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/company/shops", new { platform = "LAZ", industries = new[] { "NGA" } })).StatusCode);
        var created = await c.PostAsJsonAsync("/api/company/shops", new { platform = "LAZ", name = "KHOA LazMall", type = "mall", isNew = false, industries = new[] { "NGA", "Sức khỏe" } });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var shop = await Json(created);
        Assert.Equal("KHOA-LAZ-001", shop.GetProperty("code").GetString());
        Assert.Contains("Sức khỏe", shop.GetProperty("industryNames").EnumerateArray().Select(x => x.GetString()));
        var id = shop.GetProperty("id").GetInt32();
        var upd = await Json(await c.PutAsJsonAsync($"/api/company/shops/{id}", new { platform = "LAZ", name = "KHOA Lazada", type = "normal" }));
        Assert.Equal("normal", upd.GetProperty("type").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/company/shops/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync($"/api/company/shops/{id}")).StatusCode);
    }

    [Fact]
    public async Task ShopFile_UploadViewDownloadReplaceDelete_AndTemplates()
    {
        var c = await Register(company: "Công ty ADB");
        var shops = await Json(await c.PutAsJsonAsync("/api/company/shops", new
        {
            shops = new object[]
            {
                new { platform = "SHO", name = "ADB Shopee", industries = new[] { "NGA" } },
                new { platform = "TTK", name = "ADB TikTok", industries = new[] { "NGA" } },
            },
        }));
        var sho = shops[0].GetProperty("id").GetInt32();
        var ttk = shops[1].GetProperty("id").GetInt32();

        // File riêng từng shop: không cần cột sàn – mọi dòng tính cho sàn của shop
        var csvSho = "sku,ten_san_pham,nganh,gia_ban,gia_von,ton_kho,so_luong_ban,ma_tren_san\nAO-1,Áo thun,Thời trang,150000,70000,100,40,SP-998\nAO-2,Áo khoác,NGA,300000,150000,50,10,\n";
        using (var f1 = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(csvSho)), "file", "shopee.csv" } })
        {
            var up = await Json(await c.PostAsync($"/api/company/shops/{sho}/file", f1));
            Assert.Equal(2, up.GetProperty("skus").GetInt32());
            Assert.Equal("uploaded", up.GetProperty("shop").GetProperty("status").GetString());
        }
        var csvTtk = "sku,ten_san_pham,gia_ban,gia_von,ton_kho,so_luong_ban\nAO-1,Áo thun,155000,70000,60,25\n";
        using (var f2 = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(csvTtk)), "file", "tiktok.csv" } })
            await Json(await c.PostAsync($"/api/company/shops/{ttk}/file", f2));

        // SKU tổng hợp: sản lượng theo sàn = tổng các shop; tồn kho = tổng tồn các shop
        var ao1 = await Json(await c.GetAsync("/api/skus/AO-1"));
        Assert.Equal(40, ao1.GetProperty("sold").GetProperty("SHO").GetInt32());
        Assert.Equal(25, ao1.GetProperty("sold").GetProperty("TTK").GetInt32());
        Assert.Equal(160, ao1.GetProperty("stock").GetInt32());

        // Xem dữ liệu shop + tải xuống file gốc
        var data = await Json(await c.GetAsync($"/api/company/shops/{sho}/data"));
        Assert.Equal("SP-998", data.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("sku").GetString() == "AO-1").GetProperty("platformSku").GetString());
        Assert.Equal(csvSho, Encoding.UTF8.GetString(await c.GetByteArrayAsync($"/api/company/shops/{sho}/file")));

        // Cập nhật file shop Shopee: AO-2 không còn → chỉ còn ở dữ liệu cũ của shop → bị bỏ khỏi danh mục
        using (var f3 = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes("sku,gia_ban,gia_von,so_luong_ban\nAO-1,150000,70000,55\n")), "file", "shopee-v2.csv" } })
            await Json(await c.PostAsync($"/api/company/shops/{sho}/file", f3));
        Assert.Equal(55, (await Json(await c.GetAsync("/api/skus/AO-1"))).GetProperty("sold").GetProperty("SHO").GetInt32());

        // Xóa file shop TikTok → sản lượng TTK về 0, SKU vẫn còn vì còn bán ở Shopee
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/company/shops/{ttk}/file")).StatusCode);
        Assert.Equal(0, (await Json(await c.GetAsync("/api/skus/AO-1"))).GetProperty("sold").GetProperty("TTK").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/company/shops/{ttk}/file")).StatusCode);

        // File mẫu theo shop: CSV và Excel thật (đọc lại được)
        var tplCsv = Encoding.UTF8.GetString(await c.GetByteArrayAsync($"/api/data/template?shopId={sho}"));
        Assert.Contains("ADB-SHO-001", tplCsv);
        var xlsx = await c.GetByteArrayAsync($"/api/data/template?shopId={ttk}&format=xlsx");
        var table = PlatformShock.Api.Services.Import.TableReader.Read(new MemoryStream(xlsx), "x.xlsx");
        Assert.Equal("platform", table[0][0]);
        Assert.Equal("ADB-TTK-001", table[1][1]);

        // Xóa shop → dữ liệu theo shop bị xóa
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/company/shops/{sho}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/api/skus/AO-1")).StatusCode);
    }

    // ---------------- Giai đoạn 2: dữ liệu ----------------

    [Fact]
    public async Task Data_UploadCsv_TemplateRoundTrip_AndSkuCrud()
    {
        var c = await Register();
        var csv = "platform,shop_code,sku,ten_san_pham,gia_ban,gia_von,chi_phi_quang_cao,so_luong_ban\n" +
                  "Shopee,ABC-NGA-SHO-001,NGA-T1,Áo test,150000,70000,10000,100\n" +
                  "Lazada,ABC-NGA-LAZ-001,NGA-T1,Áo test,150000,70000,10000,40\n" +
                  "Shopee,,NGB-T2,Thiếu vốn,90000,,5000,10\n";
        using var form = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "file", "shop.csv" } };

        // dryRun: chỉ xem trước
        var preview = await Json(await c.PostAsync("/api/data/upload?dryRun=true", form));
        Assert.False(preview.GetProperty("saved").GetBoolean());
        Assert.Empty((await Json(await c.GetAsync("/api/skus"))).EnumerateArray());

        using var form2 = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(csv)), "file", "shop.csv" } };
        var up = await Json(await c.PostAsync("/api/data/upload", form2));
        Assert.Equal(1, up.GetProperty("skus").GetInt32());
        Assert.Single(up.GetProperty("warnings").EnumerateArray());

        var sku = await Json(await c.GetAsync("/api/skus/NGA-T1"));
        Assert.Equal(100, sku.GetProperty("sold").GetProperty("SHO").GetInt32());
        Assert.Equal(40, sku.GetProperty("sold").GetProperty("LAZ").GetInt32());

        // File thiếu cột bắt buộc → 422
        using var bad = new MultipartFormDataContent { { new ByteArrayContent("sku,gia_ban\nA,1\n"u8.ToArray()), "file", "x.csv" } };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.PostAsync("/api/data/upload", bad)).StatusCode);
        using var pdf = new MultipartFormDataContent { { new ByteArrayContent([1, 2, 3]), "file", "x.pdf" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/data/upload", pdf)).StatusCode);

        // Template xuất ra phải import lại được
        var template = await c.GetByteArrayAsync("/api/data/template");
        using var form3 = new MultipartFormDataContent { { new ByteArrayContent(template), "file", "tpl.csv" } };
        Assert.Equal(1, (await Json(await c.PostAsync("/api/data/upload?dryRun=true", form3))).GetProperty("skus").GetInt32());

        // CRUD
        var body = new { code = "NGB-NEW", name = "Mới", industry = "NGB", price = 100000, cost = 50000, sold = new { TTK = 5 } };
        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync("/api/skus", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/api/skus", body)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/skus", body with { code = "Z", price = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/skus", body with { code = "Z2", industry = "NOPE" })).StatusCode);
        await Json(await c.PutAsJsonAsync("/api/skus/NGB-NEW", body with { price = 120000 }));
        Assert.Equal(120000, (await Json(await c.GetAsync("/api/skus/NGB-NEW"))).GetProperty("price").GetDouble());
        var filtered = await Json(await c.GetAsync("/api/skus?industry=NGB&q=mới"));
        Assert.Single(filtered.EnumerateArray());
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync("/api/skus/NGB-NEW")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/api/skus/NGB-NEW")).StatusCode);
    }

    [Fact]
    public async Task Sku_FilterByPlatformAndShop_TwoModes_LinkAndExport()
    {
        var c = await Demo(); // 5 shop: SHO-001 (Thời trang), SHO-002 (Mỹ phẩm Mall), TTK-001, TTK-002, LAZ-001
        var shops = (await Json(await c.GetAsync("/api/company/shops"))).EnumerateArray().ToList();
        int Id(string code) => shops.Single(s => s.GetProperty("code").GetString() == code).GetProperty("id").GetInt32();

        // Danh mục tổng hợp: mỗi SKU một dòng, kèm danh sách shop đang bán
        var all = (await Json(await c.GetAsync("/api/skus"))).EnumerateArray().ToList();
        Assert.Equal(10, all.Count);
        var srm = all.Single(s => s.GetProperty("code").GetString() == "NGB-SRM-01");
        Assert.Equal(["ABC-LAZ-001", "ABC-SHO-002", "ABC-TTK-002"], srm.GetProperty("shops").EnumerateArray().Select(x => x.GetString()!).ToArray());

        // Lọc theo shop cụ thể → chỉ SKU của shop đó (shop Mỹ phẩm Shopee → 5 SKU mỹ phẩm)
        var beauty = (await Json(await c.GetAsync($"/api/skus?shopId={Id("ABC-SHO-002")}"))).EnumerateArray().ToList();
        Assert.Equal(5, beauty.Count);
        Assert.All(beauty, s => Assert.Equal("NGB", s.GetProperty("industry").GetString()));
        Assert.Equal(10, (await Json(await c.GetAsync("/api/skus?platform=SHO"))).GetArrayLength());

        // SKU theo gian hàng: một sản phẩm xuất hiện ở nhiều shop (3 sàn) → 30 dòng; lọc sàn TTK → 10 dòng
        Assert.Equal(30, (await Json(await c.GetAsync("/api/skus?mode=shop"))).GetArrayLength());
        var ttk = (await Json(await c.GetAsync("/api/skus?mode=shop&platform=TTK&q=serum"))).EnumerateArray().Single();
        Assert.Equal("ABC-TTK-002", ttk.GetProperty("shopCode").GetString());

        // Liên kết SKU: thêm listing ở shop Shopee Thời trang với mã trên sàn + giá riêng → sản lượng tổng tính lại
        var link = await Json(await c.PutAsJsonAsync("/api/skus/NGB-SRM-01/links", new { shopId = Id("ABC-SHO-001"), platformSku = "SHP-777", price = 210000, stock = 50, sold = 20 }));
        Assert.Equal("SHP-777", link.GetProperty("platformSku").GetString());
        var links = await Json(await c.GetAsync("/api/skus/NGB-SRM-01/links"));
        Assert.Equal(4, links.GetProperty("links").GetArrayLength());
        Assert.Equal(420 + 20, (await Json(await c.GetAsync("/api/skus/NGB-SRM-01"))).GetProperty("sold").GetProperty("SHO").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/skus/NGB-SRM-01/links/{Id("ABC-SHO-001")}")).StatusCode);
        Assert.Equal(420, (await Json(await c.GetAsync("/api/skus/NGB-SRM-01"))).GetProperty("sold").GetProperty("SHO").GetInt32());

        // Cập nhật dữ liệu SKU (giá vốn) – không ghi đè sản lượng tính từ các shop
        var cur = await Json(await c.GetAsync("/api/skus/NGB-SRM-01"));
        await Json(await c.PutAsJsonAsync("/api/skus/NGB-SRM-01", new { code = "NGB-SRM-01", name = "Sữa rửa mặt mới", industry = "NGB", price = 200000, cost = 95000, stock = 1 }));
        var upd = await Json(await c.GetAsync("/api/skus/NGB-SRM-01"));
        Assert.Equal(95000, upd.GetProperty("cost").GetDouble());
        Assert.Equal(cur.GetProperty("stock").GetInt32(), upd.GetProperty("stock").GetInt32());

        // Tải xuống theo bộ lọc: CSV và Excel
        var csv = Encoding.UTF8.GetString(await c.GetByteArrayAsync($"/api/skus/export?shopId={Id("ABC-SHO-002")}"));
        Assert.Equal(6, csv.Trim().Split('\n').Length); // tiêu đề + 5 SKU
        var xlsx = PlatformShock.Api.Services.Import.TableReader.Read(new MemoryStream(await c.GetByteArrayAsync("/api/skus/export?mode=shop&platform=LAZ&format=xlsx")), "a.xlsx");
        Assert.Equal(11, xlsx.Count);
        Assert.Equal("ABC-LAZ-001", xlsx[1][0]);

        // Trả lại dữ liệu demo (tài khoản demo dùng chung giữa các test)
        await Json(await c.PutAsJsonAsync("/api/skus/NGB-SRM-01", new { code = "NGB-SRM-01", name = cur.GetProperty("name").GetString(), industry = "NGB", price = 200000, cost = 100000, pack = 5000, ship = 8000, ads = 12000, voucher = 6000, returnRate = 0.03, cancelRate = 0.01 }));
    }

    [Fact]
    public async Task Tenants_AreIsolated()
    {
        var a = await Register();
        var b = await Register();
        await Json(await a.PostAsync("/api/data/sample", null));
        Assert.Equal(10, (await Json(await a.GetAsync("/api/skus"))).GetArrayLength());
        Assert.Equal(0, (await Json(await b.GetAsync("/api/skus"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync("/api/skus/NGB-SRM-01")).StatusCode);
    }

    // ---------------- Giai đoạn 2–4: phân tích ----------------

    [Fact]
    public async Task Analysis_DashboardImpactCompareSimulateAllocate()
    {
        var c = await Demo();
        var dash = await Json(await c.GetAsync("/api/analysis/dashboard"));
        var kpi = dash.GetProperty("kpi");
        Assert.True(kpi.GetProperty("profitDrop").GetDouble() > 0);
        Assert.Equal(10, kpi.GetProperty("totalSkus").GetInt32());
        Assert.Equal(6, dash.GetProperty("history").GetProperty("months").GetArrayLength());
        Assert.True(dash.GetProperty("simulatedData").GetBoolean());

        var impact = await Json(await c.GetAsync("/api/analysis/impact?platform=SHO&sort=margin"));
        var rows = impact.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(10, rows.Count);
        Assert.All(rows, r => Assert.Equal("SHO", r.GetProperty("platform").GetString()));
        var srm = rows.Single(r => r.GetProperty("sku").GetString() == "NGB-SRM-01");
        Assert.Equal(-9000, srm.GetProperty("delta").GetDouble(), 3);  // khớp frontend
        Assert.Equal("2026-12-01", impact.GetProperty("summary").GetProperty("earliestEffective").GetString());

        var cmp = await Json(await c.GetAsync("/api/analysis/compare/NGB-SRM-01?which=cur"));
        Assert.Equal(3, cmp.GetProperty("platforms").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/api/analysis/compare/NOPE")).StatusCode);

        var sim = await Json(await c.PostAsJsonAsync("/api/analysis/simulate",
            new { sku = "NGB-SRM-01", platform = "SHO", elasticity = -1.3, whatIf = new { price = 5, voucher = -50, ads = 0, fee = 0 } }));
        Assert.Equal(5, sim.GetProperty("result").GetProperty("scenarios").GetArrayLength());
        Assert.True(sim.GetProperty("context").GetProperty("hasChange").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/analysis/simulate", new { sku = "NGB-SRM-01", platform = "XXX" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/analysis/simulate", new { sku = "NGB-SRM-01", platform = "SHO", elasticity = 3 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/analysis/simulate", new { sku = "NGB-SRM-01", platform = "SHO", whatIf = new { price = 90 } })).StatusCode);

        var alloc = await Json(await c.GetAsync("/api/analysis/allocate?adsBudget=60000000&promoBudget=30000000&capacity=100"));
        Assert.True(alloc.GetProperty("overCapacity").GetBoolean());
        var weights = alloc.GetProperty("platforms").EnumerateArray().Sum(p => p.GetProperty("weight").GetDouble());
        Assert.Equal(1, weights, 6);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/analysis/allocate?capacity=0")).StatusCode);
    }

    [Fact]
    public async Task Overview_FiltersKpisCostStructurePolicyImpactSkuStatus()
    {
        var c = await Demo();
        var o = (await Json(await c.GetAsync("/api/analysis/overview?period=30d"))).GetProperty("overview");
        var k = o.GetProperty("kpi");
        double V(JsonElement e, string p) => e.GetProperty(p).GetDouble();
        // Tổng chi phí = doanh thu − lợi nhuận; biên = LN / DT
        Assert.Equal(V(k, "revenue") - V(k, "profit"), V(k, "totalCost"), 0);
        Assert.Equal(V(k, "profit") / V(k, "revenue"), V(k, "margin"), 6);
        Assert.True(V(k, "profitAfterPolicy") < V(k, "profit"));
        Assert.Equal(JsonValueKind.Number, k.GetProperty("revenueChange").ValueKind); // so với kỳ trước từ lịch sử

        // Kỳ 7 ngày = 7/30 tháng; 3 tháng = 3 lần
        var w = (await Json(await c.GetAsync("/api/analysis/overview?period=7d"))).GetProperty("overview").GetProperty("kpi");
        Assert.Equal(V(k, "revenue") * 7 / 30, V(w, "revenue"), 0);
        var q = (await Json(await c.GetAsync("/api/analysis/overview?period=3m"))).GetProperty("overview");
        Assert.Equal(V(k, "revenue") * 3, V(q.GetProperty("kpi"), "revenue"), 0);
        Assert.Equal(3, q.GetProperty("timeline").GetProperty("months").GetArrayLength());
        var cu = (await Json(await c.GetAsync("/api/analysis/overview?period=custom&from=2026-11-01&to=2026-11-15"))).GetProperty("overview");
        Assert.Equal(15, cu.GetProperty("filter").GetProperty("days").GetDouble());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync("/api/analysis/overview?period=custom&from=2026-11-15&to=2026-11-01")).StatusCode);

        // Lọc sàn / shop / ngành
        var sho = (await Json(await c.GetAsync("/api/analysis/overview?platform=SHO"))).GetProperty("overview");
        Assert.All(sho.GetProperty("skuPerformance").EnumerateArray(), r => Assert.Equal("SHO", r.GetProperty("platform").GetString()));
        var shops = (await Json(await c.GetAsync("/api/company/shops"))).EnumerateArray().ToList();
        var mall = shops.Single(s => s.GetProperty("code").GetString() == "ABC-SHO-002").GetProperty("id").GetInt32();
        var one = (await Json(await c.GetAsync($"/api/analysis/overview?shops={mall}"))).GetProperty("overview");
        Assert.Equal(5, one.GetProperty("kpi").GetProperty("totalSkus").GetInt32());
        Assert.All(one.GetProperty("skuPerformance").EnumerateArray(), r => Assert.Equal("ABC-SHO-002", r.GetProperty("shops")[0].GetProperty("code").GetString()));
        var nga = (await Json(await c.GetAsync("/api/analysis/overview?industry=NGA"))).GetProperty("overview");
        Assert.All(nga.GetProperty("skuPerformance").EnumerateArray(), r => Assert.Equal("NGA", r.GetProperty("industry").GetString()));

        // Cơ cấu chi phí: tỷ trọng cộng lại = 1, khoản lớn nhất được chỉ rõ
        var cs = o.GetProperty("costStructure");
        Assert.Equal(1, cs.GetProperty("items").EnumerateArray().Sum(x => x.GetProperty("share").GetDouble()), 6);
        Assert.Equal("Giá vốn hàng bán", cs.GetProperty("largest").GetString());

        // Tác động chính sách: Shopee & TikTok có thay đổi, kèm shop/SKU bị ảnh hưởng
        var imp = o.GetProperty("policyImpact").EnumerateArray().ToList();
        Assert.Equal(["SHO", "TTK"], imp.Select(x => x.GetProperty("platform").GetString()!).ToArray());
        Assert.Contains("ABC-SHO-002", imp[0].GetProperty("affectedShops").EnumerateArray().Select(x => x.GetString()));
        Assert.True(V(imp[0], "feesAfter") > V(imp[0], "feesBefore"));

        // Bảng SKU: sắp theo mức ưu tiên (thua lỗ → giảm mạnh → ...), trạng thái đúng ngưỡng
        var rows = o.GetProperty("skuPerformance").EnumerateArray().ToList();
        Assert.Equal(rows.Select(r => r.GetProperty("priority").GetInt32()).Order().ToArray(), rows.Select(r => r.GetProperty("priority").GetInt32()).ToArray());
        foreach (var r in rows)
        {
            var (st, _, _) = SkuStatus.Classify(V(r, "profit"), V(r, "profitAfter"));
            Assert.Equal(st, r.GetProperty("status").GetString());
        }
        // Danh sách chính sách mới nhất có link nguồn chính thức
        Assert.All(o.GetProperty("latestPolicies").EnumerateArray(), p => Assert.StartsWith("https://", p.GetProperty("sourceUrl").GetString()));
    }

    [Fact]
    public async Task Library_CategoryMatrix_FeeGroups_ChangesAffectingMySkus_Search()
    {
        var c = await Demo();
        var o = await Json(await c.GetAsync("/api/library/overview"));
        // Bảng 17 danh mục cấp 1 × 6 cột; Vẻ đẹp Shopee 17%, Lazada 3,3–4,4%; đánh dấu danh mục của tôi
        Assert.Equal(6, o.GetProperty("columns").GetArrayLength());
        var rows = o.GetProperty("matrix").EnumerateArray().ToList();
        Assert.Equal(17, rows.Count);
        var beauty = rows.Single(r => r.GetProperty("category").GetString() == "Vẻ đẹp");
        Assert.True(beauty.GetProperty("mine").GetBoolean());
        Assert.Equal(0.17, beauty.GetProperty("cells")[0].GetProperty("max").GetDouble(), 6);
        Assert.Equal(0.18, beauty.GetProperty("cells")[0].GetProperty("nextMax").GetDouble(), 6); // sắp tăng
        Assert.Equal(0.044, beauty.GetProperty("cells")[4].GetProperty("max").GetDouble(), 6);

        // 3 nhóm phí: phí chung (bắt buộc), phí riêng ngành hàng (bắt buộc), phí dịch vụ (không bắt buộc)
        var groups = o.GetProperty("groups").EnumerateArray().ToList();
        Assert.Equal(["general", "category", "service"], groups.Select(g => g.GetProperty("key").GetString()!).ToArray());
        Assert.False(groups[2].GetProperty("mandatory").GetBoolean());
        var ngb = groups[1].GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("name").GetString()!.Contains("NGB"));
        var shoCell = ngb.GetProperty("cells")[0];
        Assert.True(shoCell.GetProperty("changed").GetBoolean()); // Mỹ phẩm Shopee 10% → 13%
        Assert.Equal(0.13, shoCell.GetProperty("next").GetDouble(), 6);

        // Thay đổi: sắp hiệu lực trước, kèm số SKU của tôi bị ảnh hưởng
        var changes = o.GetProperty("changes").EnumerateArray().ToList();
        Assert.Equal("upcoming", changes[0].GetProperty("status").GetString());
        var beautyCat = changes.Single(x => x.GetProperty("kind").GetString() == "category" && x.GetProperty("title").GetString() == "Phí cố định Vẻ đẹp");
        Assert.Equal(5, beautyCat.GetProperty("affectedSkus").GetInt32());   // 5 SKU mỹ phẩm bán trên Shopee
        Assert.True(o.GetProperty("summary").GetProperty("affectedSkus").GetInt32() > 0);

        // Tìm tới danh mục cấp 3 theo mã hoặc tên
        var hit = (await Json(await c.GetAsync("/api/library/categories?q=11424&status=current"))).EnumerateArray().Single();
        Assert.Equal("Điện tử > Âm thanh > Âm thanh tại nhà > Dàn âm thanh tại gia", hit.GetProperty("path").GetString());
        Assert.Equal(0.146, hit.GetProperty("maxRate").GetDouble(), 6);
        var mine = (await Json(await c.GetAsync("/api/library/categories?mine=true&level=3"))).EnumerateArray().ToList();
        Assert.NotEmpty(mine);
        Assert.All(mine, r => Assert.True(r.GetProperty("mine").GetBoolean()));
    }

    [Fact]
    public async Task Pricing_ContextTable_BulkEditSkipsConfirmed_Confirm_Suggest_FromSim()
    {
        var c = await Register(company: "Công ty GIA");
        var shops = await Json(await c.PutAsJsonAsync("/api/company/shops", new
        {
            shops = new object[] { new { platform = "SHO", name = "GIA Mall", type = "mall", industries = new[] { "NGB" } }, new { platform = "TTK", name = "GIA TikTok", industries = new[] { "NGA", "NGB" } } },
        }));
        await Json(await c.PostAsync("/api/data/sample", null));
        var sho = shops[0].GetProperty("id").GetInt32();

        var ctx = await Json(await c.GetAsync("/api/pricing/context?platform=SHO"));
        Assert.Single(ctx.GetProperty("shops").EnumerateArray());
        Assert.Equal(JsonValueKind.Number, ctx.GetProperty("upcoming").GetProperty("daysLeft").ValueKind);
        Assert.Contains(ctx.GetProperty("columns").EnumerateArray(), x => x.GetProperty("key").GetString() == "piship");

        // Bảng SKU của shop theo chính sách sắp diễn ra (shop Shopee duy nhất nhận cả 10 SKU), phí hạ tầng 3.000đ, Mall có phụ phí danh mục
        var t = await Json(await c.GetAsync($"/api/pricing?shopId={sho}&which=next"));
        Assert.Equal(10, t.GetProperty("totalSkus").GetInt32());
        Assert.True(t.GetProperty("mallPremium").GetDouble() > 0);
        var srm = t.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("sku").GetString() == "NGB-SRM-01");
        Assert.Equal(3000, srm.GetProperty("fees").GetProperty("infra").GetDouble());
        Assert.True(srm.GetProperty("profitAfter").GetDouble() < srm.GetProperty("profitBefore").GetDouble());
        Assert.False(srm.GetProperty("confirmed").GetBoolean());

        // Xác nhận 1 SKU → khóa; sửa SKU đã khóa → 409; sửa hàng loạt chỉ áp cho SKU chưa xác nhận
        await Json(await c.PostAsJsonAsync("/api/pricing/confirm", new { shopId = sho, which = "next", skus = new[] { "NGB-SRM-01" } }));
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync($"/api/pricing/{sho}/NGB-SRM-01?which=next", new { affiliatePct = 0.05 })).StatusCode);
        var bulk = await Json(await c.PostAsJsonAsync("/api/pricing/bulk", new { shopId = sho, which = "next", affiliatePct = 0.03, voucherOn = true }));
        Assert.Equal(9, bulk.GetProperty("updated").GetInt32());
        Assert.Equal(1, bulk.GetProperty("skipped").GetInt32());
        t = await Json(await c.GetAsync($"/api/pricing?shopId={sho}&which=next"));
        var rows = t.GetProperty("rows").EnumerateArray().ToList();
        var locked = rows.Single(r => r.GetProperty("sku").GetString() == "NGB-SRM-01");
        Assert.Equal(0, locked.GetProperty("affiliatePct").GetDouble());
        Assert.All(rows.Where(r => r.GetProperty("sku").GetString() != "NGB-SRM-01"), r => Assert.True(r.GetProperty("voucherOn").GetBoolean()));
        Assert.Equal(locked.GetProperty("profitAfter").GetDouble(), srm.GetProperty("profitAfter").GetDouble(), 3); // LN đã lưu khi xác nhận

        // Giao diện 2: tỷ lệ mong muốn +3% → LN mục tiêu = LN thay đổi × 1,03; giá đề xuất > giá hiện tại
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"/api/pricing/{sho}/NGB-KCN-03/target?which=next", new { targetPct = 0.03 })).StatusCode);
        var sug = await Json(await c.PutAsJsonAsync($"/api/pricing/{sho}/NGB-SRM-01/target?which=next", new { targetPct = 0.03 }));
        Assert.Equal(sug.GetProperty("profitAfter").GetDouble() * 1.03, sug.GetProperty("targetProfit").GetDouble(), 3);
        Assert.True(sug.GetProperty("suggestedPrice").GetDouble() > sug.GetProperty("price").GetDouble());

        // Mô phỏng → Xác nhận: lưu kết quả mô phỏng, trạng thái đã xác nhận, nguồn "sim"
        var sim = await Json(await c.PostAsJsonAsync("/api/pricing/from-sim", new { shopId = sho, sku = "NGB-KCN-03", which = "next", profit = 14550, price = 200000, simJson = "{\"roas\":8}" }));
        Assert.True(sim.GetProperty("confirmed").GetBoolean());
        Assert.Equal("sim", sim.GetProperty("source").GetString());
        Assert.Equal(14550, sim.GetProperty("profitAfter").GetDouble());

        // Mở khóa
        Assert.Equal(2, (await Json(await c.PostAsJsonAsync("/api/pricing/unconfirm", new { shopId = sho, which = "next" }))).GetProperty("unlocked").GetInt32());
    }

    [Fact]
    public async Task FeeSim_DefaultsByCategory_FromSku_CompareThreePlatforms()
    {
        var c = await Demo();
        // Mặc định: Shopee shop thường, Sách & VPP → phí cố định 16% (mức cao nhất); TikTok Mall Vẻ đẹp → 19,8%
        var d = await Json(await c.GetAsync("/api/feesim/defaults?platform=SHO&mall=false&category=" + Uri.EscapeDataString("Sách và văn phòng phẩm")));
        Assert.Equal(0.16, d.GetProperty("input").GetProperty("fixedPct").GetDouble(), 6);
        var m = await Json(await c.GetAsync("/api/feesim/defaults?platform=TTK&mall=true&category=" + Uri.EscapeDataString("Vẻ đẹp")));
        Assert.Equal(0.198, m.GetProperty("input").GetProperty("fixedPct").GetDouble(), 6);
        Assert.Equal(0, m.GetProperty("input").GetProperty("taxPct").GetDouble()); // demo là Công ty TNHH

        // Kết quả + so sánh 3 sàn
        var r = await Json(await c.PostAsJsonAsync("/api/feesim", d.GetProperty("input")));
        Assert.Equal(3, r.GetProperty("compare").GetArrayLength());
        Assert.Single(r.GetProperty("compare").EnumerateArray(), x => x.GetProperty("current").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/feesim", new { price = 100000, items = 0 })).StatusCode);

        // Mở từ trang Tính giá: điền sẵn giá/chi phí SKU và phí theo chính sách sắp diễn ra của shop
        var shops = (await Json(await c.GetAsync("/api/company/shops"))).EnumerateArray().ToList();
        var mall = shops.Single(s => s.GetProperty("code").GetString() == "ABC-SHO-002").GetProperty("id").GetInt32();
        var fs = await Json(await c.GetAsync($"/api/feesim/defaults?shopId={mall}&sku=NGB-SRM-01&which=next"));
        var inp = fs.GetProperty("input");
        Assert.Equal(200000, inp.GetProperty("price").GetDouble());
        Assert.Equal(100000, inp.GetProperty("cost").GetDouble());
        Assert.True(inp.GetProperty("mall").GetBoolean());
        Assert.True(inp.GetProperty("fixedPct").GetDouble() > 0.13);              // 13% + phụ phí Mall danh mục
        Assert.Equal(3000 + 2700, inp.GetProperty("perOrderFee").GetDouble());    // hạ tầng + PiShip
        Assert.Equal("ABC-SHO-002", fs.GetProperty("context").GetProperty("shopCode").GetString());
    }

    async Task<HttpClient> Admin()
    {
        var c = f.CreateClient();
        var r = await Json(await c.PostAsJsonAsync("/api/auth/login", new { email = "admin@platformshock.ai", password = "admin123" }));
        Assert.Equal("admin", r.GetProperty("role").GetString());
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", r.GetProperty("token").GetString());
        return c;
    }

    [Fact]
    public async Task Admin_RoleGuard_Dashboard_Logs()
    {
        var user = await Demo();
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/admin/dashboard")).StatusCode); // người dùng thường không vào được
        var a = await Admin();
        Assert.Equal("admin", (await Json(await a.GetAsync("/api/auth/me"))).GetProperty("role").GetString());
        var d = await Json(await a.GetAsync("/api/admin/dashboard"));
        var k = d.GetProperty("kpi");
        Assert.Equal(3, k.GetProperty("platforms").GetInt32());
        Assert.True(k.GetProperty("policies").GetInt32() >= 7);
        Assert.True(k.GetProperty("needUpdate").GetInt32() >= 1);   // bản nháp chờ xác minh
        Assert.True(k.GetProperty("upcoming").GetInt32() >= 2);
        Assert.True(k.GetProperty("companies").GetInt32() >= 1);
        Assert.True(k.GetProperty("supportOpen").GetInt32() >= 1);
        Assert.NotEmpty(d.GetProperty("featureRequests").EnumerateArray());
        Assert.NotEmpty(d.GetProperty("dataAlerts").EnumerateArray());
        // Đăng nhập/đăng xuất của Admin được ghi nhật ký; lọc theo phân hệ
        await a.PostAsync("/api/auth/logout", null);
        var logs = await Json(await a.GetAsync("/api/admin/logs?module=auth"));
        var acts = logs.GetProperty("items").EnumerateArray().Select(l => l.GetProperty("action").GetString()).ToList();
        Assert.Contains("Đăng nhập", acts);
        Assert.Contains("Đăng xuất", acts);
        var one = logs.GetProperty("items")[0].GetProperty("id").GetInt32();
        Assert.Equal("auth", (await Json(await a.GetAsync($"/api/admin/logs/{one}"))).GetProperty("module").GetString());
    }

    [Fact]
    public async Task Admin_PolicyUpload_AiCompare_EditPublish_RejectStop_Versions()
    {
        var a = await Admin();
        var user = await Register(company: "Công ty NHAN");
        await Json(await user.PostAsync("/api/data/sample", null));

        // Danh sách + lọc trạng thái
        var list = await Json(await a.GetAsync("/api/admin/policies?status=pending"));
        var draft = list.GetProperty("items").EnumerateArray().First(x => x.GetProperty("code").GetString() == "CS-LAZ-2702");
        var dd = await Json(await a.GetAsync($"/api/admin/policies/{draft.GetProperty("id").GetInt32()}"));
        Assert.True(dd.GetProperty("insufficientData").GetBoolean());                       // chưa có bản cũ → chưa đủ dữ liệu
        Assert.All(dd.GetProperty("analysis").EnumerateArray(), r => Assert.Equal("Chưa đủ dữ liệu", r.GetProperty("result").GetString()));
        Assert.Equal(2, (await Json(await a.GetAsync("/api/admin/policies?platform=SHO&status=upcoming"))).GetProperty("items").GetArrayLength());

        // Tải lên phiên bản mới cho chính sách hoa hồng Shopee: AI trích xuất 13% → 15%, đối chiếu với bản hiện hành → "Tăng"
        var cur = (await Json(await a.GetAsync("/api/admin/policies?q=CS-SHO-2611"))).GetProperty("items")[0].GetProperty("id").GetInt32();
        using var form = new MultipartFormDataContent
        {
            { new StringContent("Shopee điều chỉnh phí cố định ngành Mỹ phẩm 15%"), "name" },
            { new StringContent("2027-03-01"), "effective" }, { new StringContent("2027-02-01"), "announced" },
            { new ByteArrayContent(Encoding.UTF8.GetBytes("Shopee thông báo tăng phí cố định ngành Mỹ phẩm từ 13% lên 15%, áp dụng từ ngày 01/03/2027. Điều kiện áp dụng: shop Mall.")), "file", "tb-shopee.txt" },
        };
        var created = await a.PostAsync($"/api/admin/policies/{cur}/version", form);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var v3 = await Json(created);
        Assert.Equal(3, v3.GetProperty("version").GetInt32());
        Assert.Equal(0.15, v3.GetProperty("newValue").GetDouble(), 6);
        Assert.Equal("Vẻ đẹp", v3.GetProperty("category").GetString());
        var rows = v3.GetProperty("analysis").EnumerateArray().ToList();
        Assert.Equal("Tăng", rows[0].GetProperty("result").GetString());
        Assert.Equal("Thay đổi", rows.Single(r => r.GetProperty("item").GetString() == "Ngày hiệu lực").GetProperty("result").GetString());
        var id3 = v3.GetProperty("id").GetInt32();

        // Công bố khi thiếu nguồn → 400 (nguồn kế thừa từ bản trước nên phải xóa để thử); chỉnh sửa thông tin rồi công bố
        await Json(await a.PutAsJsonAsync($"/api/admin/policies/{id3}", new { sourceUrl = "" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync($"/api/admin/policies/{id3}/publish", new { })).StatusCode);
        await Json(await a.PutAsJsonAsync($"/api/admin/policies/{id3}", new { sourceUrl = "https://banhang.shopee.vn/edu/", newValue = 0.15 }));
        await Json(await a.PostAsync($"/api/admin/policies/{id3}/draft", null));
        var pub = await Json(await a.PostAsJsonAsync($"/api/admin/policies/{id3}/publish", new { reason = "Đã đối chiếu văn bản gốc" }));
        Assert.True(pub.GetProperty("appliedCompanies").GetInt32() >= 1);
        // Doanh nghiệp nhận thay đổi: biểu phí NGB (Mỹ phẩm → danh mục Vẻ đẹp) 15% + văn bản trong thư viện có link nguồn
        var pols = await Json(await user.GetAsync("/api/policies"));
        Assert.Equal(0.15, pols.EnumerateArray().Single(p => p.GetProperty("platform").GetString() == "SHO").GetProperty("next").GetProperty("commission").GetProperty("NGB").GetDouble(), 6);
        var docs = (await Json(await user.GetAsync("/api/policies/docs?platform=SHO"))).EnumerateArray().ToList();
        Assert.Contains(docs, d => d.GetProperty("adminPolicyId").ValueKind == JsonValueKind.Number && d.GetProperty("sourceUrl").GetString() == "https://banhang.shopee.vn/edu/");
        Assert.Equal(HttpStatusCode.Conflict, (await a.PutAsJsonAsync($"/api/admin/policies/{id3}", new { name = "x" })).StatusCode); // đã công bố → không sửa

        // Lịch sử thay đổi: chuỗi 3 phiên bản + nhật ký công bố
        var det = await Json(await a.GetAsync($"/api/admin/policies/{id3}"));
        Assert.Equal(3, det.GetProperty("versions").GetArrayLength());
        Assert.Contains(det.GetProperty("history").EnumerateArray(), l => l.GetProperty("action").GetString() == "Công bố chính sách");
        Assert.Contains("13% lên 15%", Encoding.UTF8.GetString(await a.GetByteArrayAsync($"/api/admin/policies/{id3}/file")));

        // Từ chối bản nháp (bắt buộc lý do); ngừng áp dụng / khôi phục
        var did = draft.GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync($"/api/admin/policies/{did}/reject", new { })).StatusCode);
        Assert.Equal("rejected", (await Json(await a.PostAsJsonAsync($"/api/admin/policies/{did}/reject", new { reason = "Sai nguồn" }))).GetProperty("status").GetString());
        Assert.Equal("stopped", (await Json(await a.PostAsJsonAsync($"/api/admin/policies/{id3}/status", new { status = "stopped", reason = "Sàn thu hồi" }))).GetProperty("status").GetString());
        Assert.Equal("expired", (await Json(await a.GetAsync($"/api/admin/policies/{id3}"))).GetProperty("status").GetString());
        Assert.Equal("published", (await Json(await a.PostAsJsonAsync($"/api/admin/policies/{id3}/status", new { status = "published" }))).GetProperty("status").GetString());

        // Tải lên chính sách mới không có file lẫn nội dung → 400
        using var empty = new MultipartFormDataContent { { new StringContent("LAZ"), "platform" }, { new StringContent(PolicyGroupsName), "group" }, { new StringContent("X"), "name" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsync("/api/admin/policies", empty)).StatusCode);
    }

    const string PolicyGroupsName = "Vận chuyển";

    [Fact]
    public async Task Admin_Companies_LockUnlock_Plan_Support()
    {
        var a = await Admin();
        var email = $"lock{Guid.NewGuid():N}@shop.vn";
        var u = f.CreateClient();
        var tok = (await Json(await u.PostAsJsonAsync("/api/auth/register", new { email, password = "secret12", companyName = "Công ty KHOATK" }))).GetProperty("token").GetString();
        u.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tok);

        // Người dùng gửi yêu cầu hỗ trợ
        var sr = await Json(await u.PostAsJsonAsync("/api/support", new { category = "data", title = "Không tải được file", content = "File xlsx báo lỗi" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await u.PostAsJsonAsync("/api/support", new { category = "khac", title = "x", content = "y" })).StatusCode);

        // Danh sách doanh nghiệp: tìm theo email, lọc trạng thái; Admin hệ thống không nằm trong danh sách
        var cos = (await Json(await a.GetAsync($"/api/admin/companies?q={email}"))).EnumerateArray().ToList();
        var co = Assert.Single(cos);
        Assert.StartsWith("DN", co.GetProperty("code").GetString());
        var cid = co.GetProperty("id").GetInt32();
        Assert.DoesNotContain((await Json(await a.GetAsync("/api/admin/companies"))).EnumerateArray(), x => x.GetProperty("name").GetString()!.Contains("Quản trị hệ thống"));

        // Gói dịch vụ & thời hạn
        await Json(await a.PutAsJsonAsync($"/api/admin/companies/{cid}/plan", new { plan = "Pro", expires = "2027-12-31" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync($"/api/admin/companies/{cid}/plan", new { plan = "VIP" })).StatusCode);

        // Khóa: bắt buộc lý do; tài khoản bị khóa không đăng nhập được và token cũ bị chặn
        Assert.Equal(HttpStatusCode.BadRequest, (await a.PostAsJsonAsync($"/api/admin/companies/{cid}/lock", new { locked = true })).StatusCode);
        await Json(await a.PostAsJsonAsync($"/api/admin/companies/{cid}/lock", new { locked = true, reason = "Vi phạm điều khoản" }));
        Assert.Equal(HttpStatusCode.Forbidden, (await f.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password = "secret12" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await u.GetAsync("/api/skus")).StatusCode);
        Assert.Equal(1, (await Json(await a.GetAsync("/api/admin/companies?status=locked"))).EnumerateArray().Count(x => x.GetProperty("id").GetInt32() == cid));
        await Json(await a.PostAsJsonAsync($"/api/admin/companies/{cid}/lock", new { locked = false }));
        Assert.Equal(HttpStatusCode.OK, (await u.GetAsync("/api/skus")).StatusCode);

        // Chi tiết: gói, số người dùng, lịch sử hỗ trợ, lịch sử xử lý
        var det = await Json(await a.GetAsync($"/api/admin/companies/{cid}"));
        Assert.Equal("Pro", det.GetProperty("plan").GetString());
        Assert.Equal(1, det.GetProperty("userCount").GetInt32());
        Assert.Single(det.GetProperty("support").EnumerateArray());
        Assert.Equal(3, det.GetProperty("history").GetArrayLength()); // gói + khóa + mở khóa

        // Admin phản hồi, chuyển bộ phận, đóng yêu cầu → người dùng thấy phản hồi
        var sid = sr.GetProperty("id").GetInt32();
        var up = await Json(await a.PutAsJsonAsync($"/api/admin/support/{sid}", new { response = "Đã kiểm tra, vui lòng lưu lại file dạng .xlsx" }));
        Assert.Equal("processing", up.GetProperty("status").GetString());
        Assert.Equal("forwarded", (await Json(await a.PutAsJsonAsync($"/api/admin/support/{sid}", new { department = "Kỹ thuật dữ liệu" }))).GetProperty("status").GetString());
        await Json(await a.PutAsJsonAsync($"/api/admin/support/{sid}", new { status = "resolved" }));
        var mine = (await Json(await u.GetAsync("/api/support"))).EnumerateArray().Single();
        Assert.Equal("resolved", mine.GetProperty("status").GetString());
        Assert.StartsWith("Đã kiểm tra", mine.GetProperty("response").GetString());
        Assert.Contains((await Json(await a.GetAsync("/api/admin/logs?module=support"))).GetProperty("items").EnumerateArray(), l => l.GetProperty("action").GetString() == "Xử lý yêu cầu hỗ trợ");
    }

    // ---------------- Giai đoạn 3: chính sách ----------------

    [Fact]
    public async Task Policy_CompareExtractApplyActivate()
    {
        var c = await Register();
        await Json(await c.PostAsync("/api/data/sample", null));

        var cmp = await Json(await c.GetAsync("/api/policies/compare?platforms=SHO,TTK,LAZ&industry=NGB&price=200000&groups=" +
                                              Uri.EscapeDataString("Phí cố định/hoa hồng|Phí thanh toán|Vận chuyển")));
        Assert.Equal("TTK", cmp.GetProperty("cheapest").GetString());
        Assert.Equal(4, cmp.GetProperty("rows").GetArrayLength()); // 3 nhóm + ngày hiệu lực

        var lib = await Json(await c.GetAsync("/api/policies/docs?status=upcoming"));
        Assert.Equal(3, lib.GetArrayLength());

        // AI trích xuất (chưa áp dụng)
        var ex = await Json(await c.PostAsJsonAsync("/api/policies/extract",
            new { text = "Lazada thông báo tăng phí cố định ngành Thời trang từ 9% lên 11%, áp dụng từ ngày 01/02/2027." }));
        var x = ex.GetProperty("extraction");
        Assert.Equal("LAZ", x.GetProperty("platform").GetString());
        Assert.Equal("NGA", x.GetProperty("industry").GetString());

        var before = await Json(await c.GetAsync("/api/analysis/impact?platform=LAZ"));
        Assert.Equal(0, before.GetProperty("summary").GetProperty("affectedPairs").GetInt32());

        // Người dùng xác nhận → áp dụng vào biểu phí Next
        var created = await c.PostAsJsonAsync("/api/policies", ex.GetProperty("confirmRequest"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var after = await Json(await c.GetAsync("/api/analysis/impact?platform=LAZ&industry=NGA"));
        Assert.Equal(5, after.GetProperty("summary").GetProperty("affectedPairs").GetInt32());

        var alerts = await Json(await c.GetAsync("/api/alerts"));
        Assert.Contains(alerts.GetProperty("items").EnumerateArray(), a => a.GetProperty("id").GetString() == "P-LAZ-2702");

        // Thiếu ngày hiệu lực / giá trị sai → 400
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/policies", new { platform = "LAZ", feeType = "payment", newValue = 0.05 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/policies", new { platform = "LAZ", feeType = "payment", newValue = 5, effective = "2027-01-01" })).StatusCode);

        // Kích hoạt: Next → Current, văn bản upcoming → active, bản cũ cùng nhóm → expired
        await Json(await c.PostAsync("/api/policies/SHO/activate", null));
        var pols = await Json(await c.GetAsync("/api/policies"));
        var sho = pols.EnumerateArray().Single(p => p.GetProperty("platform").GetString() == "SHO");
        Assert.False(sho.GetProperty("hasChange").GetBoolean());
        Assert.Equal(0.13, sho.GetProperty("current").GetProperty("commission").GetProperty("NGB").GetDouble(), 6);
        var hist = (await Json(await c.GetAsync("/api/policies/history"))).EnumerateArray().ToList();
        Assert.Equal("expired", hist.Single(d => d.GetProperty("code").GetString() == "P-SHO-2607").GetProperty("status").GetString());
        Assert.Equal("active", hist.Single(d => d.GetProperty("code").GetString() == "P-SHO-2611").GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/policies/SHO/activate", null)).StatusCode);

        // Điều khoản văn bản
        var terms = await Json(await c.PutAsJsonAsync("/api/policies/TTK/terms", new { returns = "Trả hàng 10 ngày" }));
        Assert.Equal("Trả hàng 10 ngày", terms.GetProperty("returns").GetString());
    }

    [Fact]
    public async Task Policy_ExtractFromUploadedDocx()
    {
        var c = await Register();
        var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
        using (var w = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
            w.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>" +
                    "TikTok Shop điều chỉnh phí xử lý giao dịch từ 5% lên 6%, hiệu lực 01/03/2027.</w:t></w:r></w:p></w:body></w:document>");
        using var form = new MultipartFormDataContent { { new ByteArrayContent(ms.ToArray()), "file", "tb.docx" } };
        var r = await Json(await c.PostAsync("/api/policies/extract-file", form));
        var x = r.GetProperty("extraction").GetProperty("extraction");
        Assert.Equal("TTK", x.GetProperty("platform").GetString());
        Assert.Equal("payment", x.GetProperty("feeType").GetString());
        Assert.Equal(0.06, x.GetProperty("newValue").GetDouble(), 6);
    }

    // ---------------- Giai đoạn 5: cảnh báo, đề xuất, theo dõi, trợ lý ----------------

    [Fact]
    public async Task Alerts_Recommendations_Tracking_Assistant_Activity()
    {
        var c = await Register();
        await Json(await c.PostAsync("/api/data/sample", null));

        // Cảnh báo
        var alerts = await Json(await c.GetAsync("/api/alerts"));
        var n = alerts.GetProperty("unread").GetInt32();
        Assert.True(n > 3);
        var first = alerts.GetProperty("items")[0].GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.NoContent, (await c.PostAsync($"/api/alerts/{first}/read", null)).StatusCode);
        Assert.Equal(n - 1, (await Json(await c.GetAsync("/api/alerts/unread-count"))).GetProperty("unread").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync("/api/alerts/NOPE/read", null)).StatusCode);
        await c.PostAsync("/api/alerts/read-all", null);
        Assert.Equal(0, (await Json(await c.GetAsync("/api/alerts/unread-count"))).GetProperty("unread").GetInt32());

        // Đề xuất AI + quyết định
        var rep = await Json(await c.GetAsync("/api/report/recommendations"));
        var items = rep.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(5, items.Count);
        var id = items[0].GetProperty("recommendation").GetProperty("id").GetString();
        await Json(await c.PutAsJsonAsync($"/api/report/recommendations/{id}/decision", new { status = "ok" }));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync($"/api/report/recommendations/{id}/decision", new { status = "maybe" })).StatusCode);
        rep = await Json(await c.GetAsync("/api/report/recommendations"));
        Assert.Equal(1, rep.GetProperty("handled").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/report/recommendations/{id}/decision")).StatusCode);

        // Đề xuất tự chọn từ mô phỏng
        var custom = await Json(await c.PostAsJsonAsync("/api/report/custom", new { sku = "NGB-SER-02", platform = "TTK", scenarioKey = 2 }));
        Assert.Equal("Tăng giá bù phí", custom.GetProperty("scenario").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/report/custom/{custom.GetProperty("id").GetInt32()}")).StatusCode);

        // Theo dõi hiệu quả: 5 tuần có thực tế → độ chính xác = 1 − MAPE
        var tr = await Json(await c.GetAsync("/api/report/tracking"));
        Assert.InRange(tr.GetProperty("accuracy").GetDouble(), 0.9, 1);
        await Json(await c.PutAsJsonAsync("/api/report/tracking/6", new { actual = 71 }));
        var points = (await Json(await c.GetAsync("/api/report/tracking"))).GetProperty("points").EnumerateArray();
        Assert.Equal(6, points.Count(p => p.GetProperty("actual").ValueKind == JsonValueKind.Number));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PutAsJsonAsync("/api/report/tracking/9", new { actual = 1 })).StatusCode);

        // Trợ lý AI + lịch sử chat
        var ans = await Json(await c.PostAsJsonAsync("/api/assistant/ask", new { question = "SKU nào sẽ bị lỗ?" }));
        Assert.False(string.IsNullOrWhiteSpace(ans.GetProperty("answer").GetString()));
        Assert.Equal(2, (await Json(await c.GetAsync("/api/assistant/messages"))).GetProperty("messages").GetArrayLength());
        await c.DeleteAsync("/api/assistant/messages");
        Assert.Equal(0, (await Json(await c.GetAsync("/api/assistant/messages"))).GetProperty("messages").GetArrayLength());

        // Lịch sử hoạt động ghi lại các thao tác
        var act = (await Json(await c.GetAsync("/api/activity"))).EnumerateArray().Select(a => a.GetProperty("text").GetString()).ToList();
        Assert.Contains("Dùng dữ liệu mẫu", act);
        Assert.Contains(act, a => a!.StartsWith("Chấp nhận đề xuất"));
    }

    // ---------------- Hạ tầng ----------------

    [Fact]
    public async Task Infra_HealthOpenApiAndStaticFrontend()
    {
        var c = f.CreateClient();
        Assert.Equal("Healthy", await c.GetStringAsync("/health"));
        Assert.Contains("/api/analysis/simulate", await c.GetStringAsync("/openapi/v1.json"));
        Assert.Contains("Platform-Shock AI", await c.GetStringAsync("/"));
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/app.js")).StatusCode);
        // Mọi script cục bộ của index.html phải được phục vụ VÀ được Dockerfile copy vào image
        var index = await c.GetStringAsync("/");
        var scripts = System.Text.RegularExpressions.Regex.Matches(index, "<script src=\"([\\w.-]+\\.js)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.Contains("admin.js", scripts);
        var dockerfile = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../../Dockerfile"));
        var copyLine = dockerfile.Split('\n').Single(l => l.StartsWith("COPY index.html"));
        foreach (var s in scripts)
        {
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/" + s)).StatusCode);
            Assert.Contains(" " + s + " ", copyLine);
        }
        // Không lộ file ngoài frontend (tài liệu, mã nguồn, cấu hình)
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/.gitignore")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/Backend/src/PlatformShock.Api/appsettings.json")).StatusCode);
    }
}
