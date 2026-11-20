using System.Globalization;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>Định dạng số kiểu Việt Nam cho các câu nhận định / trợ lý AI (giống fmt, fmtM, pct ở frontend).</summary>
public static class Fmt
{
    static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>200000 → "200.000đ"</summary>
    public static string Vnd(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString("#,##0", Vi) + "đ";

    /// <summary>12_345_678 → "12,3 tr"</summary>
    public static string Mil(double v) => (v / 1e6).ToString("#,##0.#", Vi) + " tr";

    /// <summary>0.125 → "12,5%"</summary>
    public static string Pct(double v, int digits = 1) => (v * 100).ToString("F" + digits, Vi) + "%";

    /// <summary>DateOnly → "01/12/2026"</summary>
    public static string Date(DateOnly? d) => d?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
}
