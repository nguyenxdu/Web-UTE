using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace PlatformShock.Api.Services.Import;

/// <summary>
/// Lấy văn bản thuần từ file chính sách người dùng tải lên (.txt, .md, .docx).
/// ponytail: PDF chưa hỗ trợ (cần thư viện đọc PDF/OCR) – người dùng dán nội dung vào ô văn bản.
/// </summary>
public static class DocumentText
{
    public static string Read(Stream stream, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        switch (ext)
        {
            case ".txt":
            case ".md":
                return new StreamReader(stream, Encoding.UTF8, true).ReadToEnd();
            case ".docx":
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    var entry = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("File .docx không hợp lệ.");
                    using var s = entry.Open();
                    XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                    var paragraphs = XDocument.Load(s).Descendants(w + "p")
                        .Select(p => string.Concat(p.Descendants(w + "t").Select(t => t.Value)));
                    return string.Join("\n", paragraphs);
                }
            default:
                throw new InvalidDataException("Chỉ hỗ trợ .txt, .md hoặc .docx. Với PDF, hãy dán nội dung văn bản vào ô nhập.");
        }
    }
}
