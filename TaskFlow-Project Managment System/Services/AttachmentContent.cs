using System.IO.Compression;
using System.Text;

namespace TaskFlow_Project_Managment_System.Services;

internal static class AttachmentContent
{
    private static readonly byte[] Png = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly byte[] Jpeg = [255, 216, 255];
    private static readonly byte[] CompoundDocument = [208, 207, 17, 224, 161, 177, 26, 225];
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    internal static readonly string[] Extensions = [".pdf", ".png", ".jpg", ".jpeg", ".doc", ".docx", ".xls", ".xlsx", ".txt", ".csv"];

    internal static string ContentType(string extension) => extension switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".doc" => "application/msword",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xls" => "application/vnd.ms-excel",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".txt" => "text/plain",
        ".csv" => "text/csv",
        _ => "application/octet-stream"
    };

    internal static async Task<bool> MatchesAsync(IFormFile file, string extension)
    {
        await using var stream = file.OpenReadStream();
        if (extension is ".txt" or ".csv") return await IsTextAsync(stream);
        if (extension is ".docx" or ".xlsx") return IsOfficePackage(stream, extension);

        var signature = extension switch
        {
            ".pdf" => "%PDF-"u8.ToArray(),
            ".png" => Png,
            ".jpg" or ".jpeg" => Jpeg,
            ".doc" or ".xls" => CompoundDocument,
            _ => []
        };
        if (signature.Length == 0) return false;
        var prefix = new byte[signature.Length];
        return await stream.ReadAtLeastAsync(prefix, prefix.Length, false) == prefix.Length &&
            prefix.AsSpan().SequenceEqual(signature);
    }

    private static bool IsOfficePackage(Stream stream, string extension)
    {
        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var mainDocument = extension == ".docx" ? "word/document.xml" : "xl/workbook.xml";
            return archive.GetEntry("[Content_Types].xml") is not null && archive.GetEntry(mainDocument) is not null &&
                !archive.Entries.Any(entry => entry.FullName.EndsWith("/vbaProject.bin", StringComparison.OrdinalIgnoreCase));
        }
        catch (InvalidDataException) { return false; }
    }

    private static async Task<bool> IsTextAsync(Stream stream)
    {
        using var reader = new StreamReader(stream, StrictUtf8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        var buffer = new char[4096];
        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer.AsMemory())) > 0)
            {
                for (var index = 0; index < read; index++)
                {
                    var character = buffer[index];
                    if (char.IsControl(character) && character is not ('\r' or '\n' or '\t')) return false;
                }
            }
            return true;
        }
        catch (DecoderFallbackException) { return false; }
    }
}
