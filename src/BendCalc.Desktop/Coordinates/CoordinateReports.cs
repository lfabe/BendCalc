using BendCalc.Desktop.Presentation;
using BendCalc.Geometry;
using BendCalc.Infrastructure.Export;

namespace BendCalc.Desktop.Coordinates;

internal static class CoordinateReports
{
    public static CalculationReport Create(CoordinateSaved draft,GeometryOutcome outcome,DateTimeOffset date,string appVersion)
    {
        var r=draft.Request;var t=draft.Template;
        var inputs=new List<ReportItem>
        {
            new("Начальная точка",XY(r.Origin)),
            new("Касательная",Angle(r.HeadingRadians)),
            new("Сечение",r.Section.Kind switch
                { SectionKind.Round=>"круглое",SectionKind.Rectangle=>"прямоугольное",_=>"шестигранное" }),
            new("Размер сечения",Size(r.Section.Size)),
            new("Высота / ориентация",Size(r.Section.Height)+" / "+Angle(r.Section.OrientationRadians)),
            new("Режим",r.Reverse?"Обращённый обход":"Прямой обход"),
            new("Замыкание",r.Closed?"Да":"Нет")
        };
        if(r.Symmetry is { } s)
            inputs.Add(new("Ось симметрии",XY(s.Origin)+" · "+Angle(s.HeadingRadians)+
                (s.AppendReversed?" · добавлена зеркальная обратная часть":" · отражена вся цепь")));
        foreach(var p in r.Steps)
            inputs.Add(new(p.Id,$"{Kind(p.Kind)}; конец {XY(p.End)}; длина {Size(p.LengthMm)}; R {Size(p.RadiusMm)} ({Basis(p.Basis)}); поворот {Angle(p.SweepRadians)}; "+
                (p.Included?"учтён":"исключён")+(p.Branch.HasValue?$"; ветвь {Branch(p.Branch.Value)}":"")));
        foreach(var pin in r.Pins??[])
            inputs.Add(new("Привязка "+pin.Id,$"{(pin.AtStart?"начало":"конец")}; X {Size(pin.X)}; Y {Size(pin.Y)}; касательная {Angle(pin.HeadingRadians)}"));
        if(t is not null)
        {
            inputs.Add(new("Шаблон",t.Name+" · v"+t.Version+" · "+t.Id.ToString("N")));
            inputs.AddRange(t.Parameters.Select(p=>new ReportItem(p.Name,p.Expression)));
            inputs.AddRange(draft.Overrides.Select(p=>new ReportItem("Исполнение · "+p.Name,p.Expression)));
            inputs.AddRange(t.Bindings.Select(p=>new ReportItem("Связь "+p.Name,p.Field+" · "+p.StepId+(p.AtStart?" · начало":""))));
        }
        var model=outcome.Model;
        var calc=new List<ReportItem>();
        var values=new List<ReportItem>();
        if(model is not null)
        {
            foreach(var seg in model.Segments)
                calc.Add(new(seg.Id,$"{XY(seg.Start)} → {XY(seg.End)}: "+(seg.IsArc
                    ? $"R {Size(seg.Radius)} × |{Numbers.Raw(seg.SweepRadians)} рад| = {Size(seg.Length)}"
                    :Size(seg.Length))+(seg.Included?"":" · исключён")));
            values.Add(new(model.IsPartial?"Сумма включённых участков, не заготовка":"Осевая длина",
                Size(model.IsPartial?model.IncludedLength:model.Length)));
            values.Add(new("Округлённый вид (отображение)",OutputUnits.Length(model.IsPartial?model.IncludedLength:model.Length).Display));
        }
        var status=model is null?"Недействительный координатный расчёт":model.IsPartial
            ?"Частичный координатный расчёт · не длина заготовки":"Координатная ось · без припусков и технологических поправок";
        return new(new("",t?.Name??"Координатная цепь","","",""),status,date,appVersion,model is null?null:ReportDrawing.Create(model),
            inputs,new("Координатные построения","1.0.0","BendCalc, координатные построения §9; COORDINATES.md",
                "Плоская цепь из прямых и круговых дуг. Пины проверяют, а не перемещают точки."),calc,values,
            outcome.Diagnostics.Select(d=>new ReportItem(d.Code+" · "+d.Target,d.Message+" "+d.Hint)).ToArray());
    }
    private static string Size(double? d)=>d is double n?Numbers.Raw(n)+" мм":"—";
    private static string Angle(double? d)=>d is double n?Numbers.Raw(double.RadiansToDegrees(n))+"°":"—";
    private static string XY(Point2? p)=>p is Point2 x?$"({Numbers.Raw(x.X)}; {Numbers.Raw(x.Y)}) мм":"—";
    private static string Kind(CoordinateKind k)=>k switch { CoordinateKind.Line=>"Прямая",CoordinateKind.Arc=>"Дуга",_=>"Скругление" };
    private static string Basis(RadiusBasis b)=>b switch { RadiusBasis.Inner=>"внутренний",RadiusBasis.Outer=>"наружный",_=>"осевой" };
    private static string Branch(ArcBranch b)=>b switch
    {
        ArcBranch.CounterclockwiseMinor=>"малая против часовой",ArcBranch.CounterclockwiseMajor=>"большая против часовой",
        ArcBranch.ClockwiseMinor=>"малая по часовой",_=>"большая по часовой"
    };
}
