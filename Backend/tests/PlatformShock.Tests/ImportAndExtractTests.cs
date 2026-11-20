using System.IO.Compression;
using System.Text;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services.Analysis;
using PlatformShock.Api.Services.Import;

namespace PlatformShock.Tests;

/// <summary>Kiểm thử chuẩn hóa dữ liệu đa sàn (CSV/XLSX) và AI trích xuất chính sách.</summary>
public class ImportAndExtractTests
{
    static readonly string[] Inds = ["NGA", "NGB"];
    static readonly Dictionary<string, string> IndNames = new() { ["NGA"] = "Thời trang", ["NGB"] = "Mỹ phẩm" };

    [Fact]
    public void Csv_DifferentColumnNames_AreNormalized_AndSoldAggregatedByPlatform()
    {
        // Cột kiểu Shopee/Lazada khác tên, có dấu, có ngoặc kép, số có dấu chấm phân cách nghìn
        var csv = "Sàn,Mã shop,Seller SKU,Tên sản phẩm,Giá bán,Giá vốn,Quảng cáo,Units sold,Tỷ lệ hoàn,Cột lạ\n" +
                  "Shopee,ABC-NGB-SHO-001,NGB-X1,\"Serum, 30ml\",320.000đ,150000,22000,260,4%,x\n" +
                  "TikTok Shop,ABC-NGB-TTK-001,NGB-X1,\"Serum, 30ml\",320000,150000,22000,310,0.04,x\n" +
                  "Lazada,ABC-NGB-LAZ-001,NGB-X1,\"Serum, 30ml\",320000,150000,22000,90,0.04,x\n";
        var r = SkuImporter.Import(TableReader.ReadCsv(csv), 1, Inds);

        Assert.Empty(r.MissingRequired);
        Assert.Empty(r.Warnings);
        var s = Assert.Single(r.Skus);
        Assert.Equal("Serum, 30ml", s.Name);
        Assert.Equal("NGB", s.Industry);
        Assert.Equal(320000, s.Price);
        Assert.Equal(0.04, s.ReturnRate, 6);
        Assert.Equal(260, s.Sold["SHO"]);
        Assert.Equal(310, s.Sold["TTK"]);
        Assert.Equal(90, s.Sold["LAZ"]);
        Assert.DoesNotContain(r.Mapping, m => m.SourceColumn == "Cột lạ");
    }

    [Fact]
    public void Csv_MissingCost_IsReportedAsInsufficientData()
    {
        var csv = "platform,sku,gia_ban,gia_von\nShopee,A1,100000,\nShopee,A2,100000,50000\n";
        var r = SkuImporter.Import(TableReader.ReadCsv(csv), 1, Inds);
        Assert.Single(r.Skus);
        Assert.Contains(r.Warnings, w => w.Contains("thiếu giá vốn"));
    }

    [Fact]
    public void Csv_MissingRequiredColumn()
    {
        var r = SkuImporter.Import(TableReader.ReadCsv("sku,gia_ban\nA,1000\n"), 1, Inds);
        Assert.Equal(["gia_von"], r.MissingRequired);
    }

    [Fact]
    public void Csv_SemicolonSeparator()
    {
        var rows = TableReader.ReadCsv("sku;gia_ban;gia_von\r\nA;12,5;10\r\n");
        Assert.Equal(["A", "12,5", "10"], rows[1]);
        Assert.Equal(12.5, SkuImporter.ParseNumber("12,5"));
        Assert.Equal(200000, SkuImporter.ParseNumber("200.000đ"));
        Assert.True(double.IsNaN(SkuImporter.ParseNumber("")));
    }

    [Fact]
    public void Xlsx_SharedStringsAndNumbers()
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Put(string path, string xml) { using var w = new StreamWriter(zip.CreateEntry(path).Open(), Encoding.UTF8); w.Write(xml); }
            const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Put("xl/sharedStrings.xml", $"<sst xmlns=\"{ns}\"><si><t>sku</t></si><si><t>gia_ban</t></si><si><t>gia_von</t></si><si><t>NGA-Z9</t></si><si><t>platform</t></si><si><t>so_luong_ban</t></si></sst>");
            Put("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{ns}\"><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"s\"><v>1</v></c><c r=\"C1\" t=\"s\"><v>2</v></c><c r=\"D1\" t=\"s\"><v>4</v></c><c r=\"E1\" t=\"s\"><v>5</v></c></row>" +
                "<row r=\"2\"><c r=\"A2\" t=\"s\"><v>3</v></c><c r=\"B2\"><v>159000</v></c><c r=\"C2\"><v>72000</v></c><c r=\"D2\" t=\"inlineStr\"><is><t>TikTok</t></is></c><c r=\"E2\"><v>950</v></c></row>" +
                "</sheetData></worksheet>");
        }
        ms.Position = 0;
        var r = SkuImporter.Import(TableReader.Read(ms, "data.xlsx"), 1, Inds);
        var s = Assert.Single(r.Skus);
        Assert.Equal("NGA", s.Industry);         // suy ra từ tiền tố SKU
        Assert.Equal(950, s.Sold["TTK"]);
        Assert.Equal(72000, s.Cost);
    }

    [Fact]
    public void UnsupportedFileType_Throws() =>
        Assert.Throws<InvalidDataException>(() => TableReader.Read(new MemoryStream([1, 2]), "a.pdf"));

    [Fact]
    public void Extract_CommissionChange_FullFields()
    {
        var x = PolicyExtractor.Extract(
            "Shopee thông báo: kể từ ngày 01/12/2026, phí cố định ngành Mỹ phẩm sẽ được điều chỉnh từ 10% lên 13%. Thông báo ngày 05/11/2026.",
            IndNames);
        Assert.Equal("SHO", x.Platform);
        Assert.Equal(FeeTypes.Commission, x.FeeType);
        Assert.Equal("NGB", x.Industry);
        Assert.Equal(0.10, x.OldValue!.Value, 6);
        Assert.Equal(0.13, x.NewValue!.Value, 6);
        Assert.Equal(new DateOnly(2026, 12, 1), x.Effective);
        Assert.Empty(x.Missing);
        Assert.Equal(1, x.Confidence);
        Assert.True(x.NeedsConfirmation);
    }

    [Fact]
    public void Extract_FixedFeePerOrder()
    {
        var x = PolicyExtractor.Extract("TikTok Shop áp dụng phí hạ tầng 3.000đ/đơn cho tất cả ngành hàng, hiệu lực 15/01/2027.", IndNames);
        Assert.Equal("TTK", x.Platform);
        Assert.Equal(FeeTypes.Fixed, x.FeeType);
        Assert.Equal(3000, x.NewValue);
        Assert.Equal(0, x.OldValue);
        Assert.Null(x.Industry);
        Assert.Equal(new DateOnly(2027, 1, 15), x.Effective);
    }

    [Fact]
    public void Extract_MissingDate_RequiresConfirmation()
    {
        var x = PolicyExtractor.Extract("Lazada điều chỉnh phí thanh toán 4% → 5%.", IndNames);
        Assert.Equal("LAZ", x.Platform);
        Assert.Equal(FeeTypes.Payment, x.FeeType);
        Assert.Contains("effective", x.Missing);
        Assert.True(x.Confidence < 1);
    }

    [Fact]
    public void DocumentText_ReadsDocx()
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        using (var w = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
            w.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" +
                    "<w:p><w:r><w:t>Shopee tăng phí</w:t></w:r></w:p><w:p><w:r><w:t>từ 10% lên 12%</w:t></w:r></w:p></w:body></w:document>");
        ms.Position = 0;
        Assert.Equal("Shopee tăng phí\ntừ 10% lên 12%", DocumentText.Read(ms, "cs.docx"));
    }
}
