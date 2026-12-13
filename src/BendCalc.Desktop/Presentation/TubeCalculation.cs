using System.Collections.Immutable;
using BendCalc.Calculations;
using BendCalc.Spatial;
using static BendCalc.Desktop.Presentation.Numbers;

namespace BendCalc.Desktop.Presentation;

public sealed partial class TubeWorkspace
{
    private void Evaluate()
    {
        Geometry = null;
        Stock = null;
        Map = [];
        Scene = null;
        var issues = new List<Notice>();
        Notices = issues;
        var fields = draft.Inputs;

        double Read(string text, string title, bool angle = false)
        {
            if (Parse(text) is double n) return n;
            bool missing = string.IsNullOrWhiteSpace(text);
            issues.Add(new(missing ? "BC-001" : angle ? "BC-003" : "BC-002", title,
                missing ? "Нет значения." : "Незавершённое или неверное число.",
                "Введите число в указанных единицах. Разделитель — запятая или точка."));
            return double.NaN;
        }
        double FieldValue(string key) => Read(fields[key], Fields.First(f => f.Key == key).Label);
        Point3 Triple(string prefix) => new(FieldValue(prefix + "x"), FieldValue(prefix + "y"), FieldValue(prefix + "z"));

        TubeEnvelope envelope;
        if (Profile)
        {
            _ = Read(fields["orientation"], "Ориентация ширины γ", true);
            if (string.IsNullOrWhiteSpace(fields["profile"]))
                issues.Add(new("BC-001", "Обозначение профиля", "Не выбран профиль.", "Укажите точное обозначение и размер."));
            envelope = new ProfileTubeEnvelope(FieldValue("width"), FieldValue("height"), fields["profile"]);
        }
        else envelope = new RoundTubeEnvelope(FieldValue("diameter"), FieldValue("wall"));
        var elements = draft.Links.Select<TubeEntry, TubeElement>(link => link.IsArc
            ? new TubeBend(link.Id, Read(link.Size, link.Id + " · радиус"),
                double.DegreesToRadians(Read(link.Turn, link.Id + " · поворот", true)),
                double.DegreesToRadians(Read(link.Roll, link.Id + " · плоскость", true)))
            : new TubeStraight(link.Id, Read(link.Size, link.Id + " · длина"))).ToArray();
        var input = new SpatialTubeInput(Triple(""), Triple("t"), Triple("n"), envelope, elements);
        if (issues.Count > 0) return;

        Geometry = SpatialTube.Build(input);
        foreach (var issue in Geometry.Diagnostics)
            issues.Add(new(issue.Code, issue.ElementId == "" ? "Пространственная цепочка" : issue.ElementId, issue.Message,
                !Geometry.IsValid ? "Проверьте участок, сечение и начальную систему координат."
                    : "Проверьте зазор в 3D-модели. Перекрытие габаритов не доказывает столкновение материала."));
        if (!Geometry.IsValid || Geometry.TotalLengthMm is not double length) return;
        Map = Geometry.Segments.Select((s, i) => new TubeMapRow(i + 1, s)).ToArray();
        Scene = new(Geometry.Segments.Select(Sample).ToArray(), false,
            "Пространственная ось · от закрашенного начала к полому концу. Прямые и дуги рассчитаны аналитически.");

        var ends = ImmutableArray.CreateBuilder<BlankAllowance>();
        if (UseEnds)
        {
            foreach (var (key, label) in new[] { ("first", "Начальный торец"), ("last", "Конечный торец") })
            {
                double n = Read(fields[key], label);
                if (n != 0) ends.Add(new("end-" + key, label, n, fields["basis"], fields["operation"]));
            }
        }
        bool usable = MassKey != "none" && ValidMassInput(issues) && !NeedConfirmation;
        if (CanConfirm)
            issues.Add(new("BC-012", "Материал", "Применимость к текущему сечению не подтверждена.",
                "Сверьте источник и подтвердите применение данных на вкладке «Масса»."));

        // Never approximate a shaped tube by b × h. Use a documented area or mass per metre.
        MassSection section = envelope switch
        {
            RoundTubeEnvelope tube => MassSection.Tube(tube.OutsideDiameterMm, tube.WallMm),
            ProfileTubeEnvelope when usable && MassKey == "density" =>
                MassSection.Profile(SectionNote, Parse(fields["area"]), fields["areaSource"], fields["areaVersion"]),
            _ => MassSection.Profile(SectionNote)
        };
        var kind = IsExample ? MaterialDataKind.Demonstration : MaterialDataKind.User;
        var density = usable && MassKey == "density" ? new DensityRecord(fields["mid"], fields["name"],
            fields["state"], Parse(fields["density"])!.Value, fields["source"], fields["version"], fields["comment"], kind) : null;
        var linear = usable && MassKey == "linear" ? new LinearWeightRecord(fields["mid"], fields["name"],
            fields["state"], section, Parse(fields["linear"])!.Value, fields["source"], fields["version"],
            fields["comment"], kind) : null;
        Stock = BlankCalculator.Calculate(new(length, section, ends.ToImmutable(), density, linear));
        issues.AddRange(Stock.Diagnostics.Select(x => new Notice(x.Code,
            (x.Severity == DiagnosticSeverity.Error ? "Ошибка" : "Предупреждение") + " · " + x.Parameter,
            x.Reason, x.Correction)));
    }

    /// <summary>Sample analytical primitives only after length and clearance evaluation. Endpoints are the engine values.</summary>
    private static CurveStroke Sample(TubeSegment segment)
    {
        static ViewPoint Convert(Point3 p) => new(p.X, p.Y, p.Z);
        var points = ImmutableArray.CreateBuilder<ViewPoint>();
        points.Add(Convert(segment.Start));
        if (segment.Center is Point3 center && segment.TurnRad is double q)
        {
            var radius = segment.Start - center;
            var normal = segment.PlaneNormal;
            var tangent = normal.Cross(radius);
            int panels = Math.Max(2, (int)Math.Ceiling(Math.Abs(q) / Math.PI * 32));
            for (int i = 1; i < panels; i++)
            {
                var (sin, cos) = Math.SinCos(q * i / panels);
                points.Add(Convert(center + radius * cos + tangent * sin));
            }
        }
        points.Add(Convert(segment.End));
        return new(segment.Id, points.ToImmutable());
    }
}
