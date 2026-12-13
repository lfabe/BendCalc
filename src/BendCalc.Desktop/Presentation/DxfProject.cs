using System.Collections.Immutable;
using System.IO;
using BendCalc.Dxf;
using BendCalc.Geometry;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

public sealed partial class Workspace
{
    // Only paths explicitly selected in this running document can be checked again.
    // Never consult an imported project's file name, directory or embedded URI.
    private string? verifiedHash;
    private string? verifiedPath;
    private DxfVerification verification;
    private void ClearDxfSession() { verifiedHash = verifiedPath = null; verification = DxfVerification.Unchecked; }
    public DxfVerification DxfVerification => Part.Source is { } source && source.Sha256 == verifiedHash
        ? verification : DxfVerification.Unchecked;
    public bool HasDxf => Part.Source != null;
    public bool CanRecheckDxf => HasDxf && verifiedHash == Part.Source!.Sha256 && verifiedPath != null;
    public bool CanExportDxf => Drawing.Model is { IsPartial: false };
    public string DxfHash => Part.Source?.Sha256 ?? "";
    public string DxfDetails => Part.Source?.Description ?? "";
    public string DxfStatus => DxfVerification switch
    {
        DxfVerification.Matched => "При последней проверке SHA-256 совпал.",
        DxfVerification.Changed => "Источник изменён: SHA-256 не совпадает. Геометрия сохранена без замены.",
        DxfVerification.Missing => "Файл отсутствует. Используется геометрия проекта.",
        DxfVerification.Unreadable => "Не удалось прочитать источник. Используется геометрия проекта.",
        _ => "Источник не проверен. Выберите файл для сверки. Используется геометрия проекта."
    };
    public string DxfSummary => Part.Source is { } s
        ? $"DXF · {s.Name}{(s.Edited ? " · копия изменена" : "")}{(s.Partial ? $" · исключено: {s.Omitted.Length}" : "")} · {DxfStatus}"
        : "";

    public DxfVerification VerifyDxf(string file)
    {
        if (Part.Source == null) throw new InvalidOperationException("В текущей детали нет ссылки на DXF.");
        verifiedHash = Part.Source.Sha256;
        verifiedPath = Path.GetFullPath(file);
        verification = DxfFiles.Compare(verifiedPath, verifiedHash);
        Changed(nameof(DxfVerification)); Changed(nameof(DxfStatus)); Changed(nameof(DxfSummary)); Changed(nameof(CanRecheckDxf));
        return verification;
    }

    public void RecheckDxf()
    {
        if (CanRecheckDxf) VerifyDxf(verifiedPath!);
    }

    public DxfWorkspace CreateDxf()
    {
        var section = GeometryPresenter.ReadSection(Part, (_, value, _, _) => Parse(value) ?? double.NaN);
        bool valid = section.Size > 0 && double.IsFinite(section.Size) &&
            (section.Kind == SectionKind.Round || section.OrientationRadians is double angle && double.IsFinite(angle)) &&
            (section.Kind != SectionKind.Rectangle || section.Height is > 0);
        string description = "Сечение при импорте: " + string.Join(" · ", SectionFields.Select(f =>
            $"{f.Label}: {f.Text} {f.Unit}"));
        return new(Part, valid ? section : null, description);
    }

    public bool ApplyDxf(DxfWorkspace editor)
    {
        if (!ReferenceEquals(editor.Original, Part))
            return editor.Reject(new("BC-013", "Сечение", "Параметры проекта изменились.", "Откройте диалог DXF заново."));
        if (editor.Confirm() is not { } imported) return false;
        var model = imported.Model;
        var first = model.Segments[0];
        var placement = Part.Placement.SetItem("x", Raw(first.Start.X)).SetItem("y", Raw(first.Start.Y))
            .SetItem("heading", Raw(double.RadiansToDegrees(first.StartHeadingRadians)));
        int arcs = 0, lines = 0;
        var rows = model.Segments.Select(s => new LinkDraft(s.IsArc ? "A" + ++arcs : "S" + ++lines, s.Id,
            Raw(s.Radius ?? s.Length), s.IsArc ? Raw(double.RadiansToDegrees(s.SweepRadians)) : null,
            RadiusBasis.Axis, s.Included)).ToImmutableArray();
        var next = new PartDraft(null, "1.0.0", "tangent", null, Part.Parameters.Clear(), placement,
            Part.Section, false, false, model.Closed, rows, imported.Origin);
        var editors = rows.Select((r, index) => new ChainLink(index, () => r,
            _ => throw new InvalidOperationException("Проверочная цепочка доступна только для чтения."))).ToArray();
        var trial = GeometryPresenter.Evaluate(engine, next, [], editors);
        if (trial.Model is not { } rebuilt || !SameShape(model, rebuilt))
            return editor.Reject(new("BC-013", "Цепочка", "Редактируемая копия не воспроизводит исходную геометрию.",
                "Импорт отменён. Проверьте размерную базу, единицы и точность координат."));
        verifiedHash = imported.Origin.Sha256;
        verifiedPath = imported.Path;
        verification = DxfVerification.Matched;
        Commit(state with { Part = next, Blank = null, Identity = null }, true, false);
        return true;
    }

    private static bool SameShape(GeometryModel source, GeometryModel copy)
    {
        var t = new Tolerances();
        bool Near(Point2 p, Point2 q) => double.Hypot(p.X - q.X, p.Y - q.Y) <= t.PositionMm;
        bool Same(Segment s, Segment c) => s.Included == c.Included && Near(s.Start, c.Start) && Near(s.End, c.End)
            && Math.Abs(s.SweepRadians - c.SweepRadians) <= t.AngleRadians &&
            Math.Abs((s.Radius ?? 0) - (c.Radius ?? 0)) <= t.PositionMm &&
            s.IsArc == c.IsArc && (s.Center is not Point2 center || Near(center, c.Center!.Value));
        bool Match(IReadOnlyList<Segment> a, IReadOnlyList<Segment> b) =>
            a.Count == b.Count && a.Zip(b, Same).All(x => x);
        return source.Closed == copy.Closed && source.IsPartial == copy.IsPartial &&
            Math.Abs(source.Length - copy.Length) <= t.PositionMm && Match(source.Segments, copy.Segments) &&
            Match(source.LeftBoundary, copy.LeftBoundary) && Match(source.RightBoundary, copy.RightBoundary);
    }

    public void ExportDxf(string file, bool includeContour, bool radii)
    {
        if (Drawing.Model is not { IsPartial: false } model)
            throw new InvalidOperationException("DXF доступен только для полной проверенной геометрии.");
        List<DxfLine> aux = [];
        if (radii)
            foreach (var arc in model.Segments.Where(s => s.IsArc))
            {
                aux.Add(new(arc.Center!.Value, arc.Start));
                if (Math.Abs(arc.SweepRadians) != Math.Tau) aux.Add(new(arc.Center.Value, arc.End));
            }
        DxfFiles.WriteNew(file, DxfExchange.Export(model, includeContour, auxiliaryLines: aux));
    }
}
