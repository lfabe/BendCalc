using BendCalc.Infrastructure.Export;

namespace BendCalc.Desktop.Presentation;

/// <summary>Printing is tied to one result and its own identity, never to the currently focused tab.</summary>
public sealed record SheetPreview(CalculationReport Snapshot, string Caption, Action<ReportIdentity> Remember,
    Drawing? Part = null, CurveScene? Scene = null, bool Row = false);

public sealed partial class Workspace
{
    public SheetPreview PartSheet(bool row)
    {
        var report = CreateReport(row, ReportIdentityFor(row), DateTimeOffset.Now);
        return new(report, row ? "Исполнение · " + Batch.Selected!.Summary : "Деталь · " + FormName,
            meta => RememberIdentity(meta, row), row ? Batch.Selected!.Drawing : Drawing, Row: row);
    }

    public SheetPreview MethodSheet() => new(CreateMethodReport(MethodIdentity, DateTimeOffset.Now),
        "Отдельный расчёт · " + ActiveMethod.Name, RememberMethodIdentity, Scene: Evaluation.Scene);
}
