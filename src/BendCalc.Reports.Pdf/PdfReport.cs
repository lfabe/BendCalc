using BendCalc.Infrastructure.Export;
using PdfSharp.Pdf;

namespace BendCalc.Reports.Pdf;

/// <summary>Offline, print-oriented projection of an existing calculation. Does not recompute quantities.</summary>
public static class PdfReport
{
    // PDFsharp's resolver and font caches are process-wide. Do not replace a resolver owned by another component.
    private static readonly Lock Gate = new();

    public static byte[] Render(CalculationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentException.ThrowIfNullOrWhiteSpace(report.Status);
        lock (Gate)
        {
            ReportFonts.Register();
            using var document = new PdfDocument();
            document.Info.Title = "Расчёт заготовки";
            document.Info.Creator = "BendCalc";
            document.Info.Author = "";
            using (var sheet = new ReportLayout(document, report))
                sheet.Draw();
            using var buffer = new MemoryStream();
            document.Save(buffer, closeStream: false);
            return buffer.ToArray();
        }
    }

    /// <summary>Creates a new PDF only. Never overwrites an existing destination or exposes a partial document.</summary>
    public static void WriteNew(string path, CalculationReport report)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var target = Path.GetFullPath(path);
        if (!".pdf".Equals(Path.GetExtension(target), StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(target).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Укажите имя файла с расширением .pdf.", nameof(path));

        var bytes = Render(report);
        var temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}.pdf.tmp");
        var created = false;
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, target, overwrite: false);
            created = false;
        }
        finally
        {
            if (created) File.Delete(temp);
        }
    }
}
