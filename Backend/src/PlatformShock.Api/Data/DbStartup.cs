using Microsoft.EntityFrameworkCore;

namespace PlatformShock.Api.Data;

/// <summary>
/// Chọn provider DB và khởi tạo schema.
///  - Mặc định PostgreSQL. <c>Database:Provider=sqlite</c> dùng SQLite (dev/test khi máy không có Postgres).
///  - EnsureCreated không thêm bảng/cột mới vào DB đã tồn tại → lưu phiên bản schema trong bảng
///    <c>psai_schema</c>; khác phiên bản thì báo lỗi rõ ràng, hoặc tạo lại DB nếu bật
///    <c>Database:ResetOnSchemaChange=true</c> (MVP: dữ liệu mẫu, chấp nhận mất dữ liệu).
/// ponytail: chuyển sang EF Migrations khi cần nâng cấp schema mà giữ dữ liệu thật.
/// </summary>
public static class DbStartup
{
    /// <summary>Tăng số này mỗi khi entity/bảng thay đổi.</summary>
    public const int SchemaVersion = 5;

    public static bool IsSqlite(IConfiguration cfg) =>
        string.Equals(cfg["Database:Provider"], "sqlite", StringComparison.OrdinalIgnoreCase);

    public static void UseConfiguredProvider(this DbContextOptionsBuilder o, IConfiguration cfg, string conn)
    {
        if (IsSqlite(cfg)) o.UseSqlite(conn);
        else o.UseNpgsql(conn);
    }

    public static async Task InitializeAsync(AppDbContext db, IConfiguration cfg, ILogger log)
    {
        // Postgres có thể chưa sẵn sàng ngay khi container khởi động → thử lại tối đa ~60 giây
        for (var attempt = 1; ; attempt++)
        {
            try { await EnsureSchemaAsync(db, cfg, log); return; }
            catch (Exception ex) when (attempt < 30 && ex is Npgsql.NpgsqlException or System.Net.Sockets.SocketException)
            {
                log.LogWarning("Chưa kết nối được database (lần {Attempt}): {Message}", attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        }
    }

    static async Task EnsureSchemaAsync(AppDbContext db, IConfiguration cfg, ILogger log)
    {
        if (await db.Database.EnsureCreatedAsync())
        {
            await WriteVersionAsync(db);
            return;
        }
        var current = await ReadVersionAsync(db);
        if (current == SchemaVersion) return;

        if (!cfg.GetValue("Database:ResetOnSchemaChange", false))
            throw new InvalidOperationException(
                $"Database đang ở phiên bản schema {current?.ToString() ?? "cũ"}, ứng dụng cần phiên bản {SchemaVersion}. " +
                "Xóa dữ liệu cũ (docker compose down -v) hoặc đặt Database__ResetOnSchemaChange=true để tự tạo lại database.");

        log.LogWarning("Schema thay đổi ({Old} → {New}): tạo lại database.", current, SchemaVersion);
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();
        await WriteVersionAsync(db);
    }

    static async Task WriteVersionAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS psai_schema (version INTEGER NOT NULL)");
        await db.Database.ExecuteSqlRawAsync("DELETE FROM psai_schema");
        await db.Database.ExecuteSqlRawAsync($"INSERT INTO psai_schema (version) VALUES ({SchemaVersion})");
    }

    static async Task<int?> ReadVersionAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS psai_schema (version INTEGER NOT NULL)");
        return await db.Database.SqlQueryRaw<int>("SELECT version AS \"Value\" FROM psai_schema").FirstOrDefaultAsync() is var v and > 0 ? v : null;
    }
}
