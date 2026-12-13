using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BendCalc.Calculations;
using BendCalc.Desktop.Presentation;
using BendCalc.Desktop.Profiles;
using BendCalc.Dxf;
using BendCalc.Geometry;
using BendCalc.Infrastructure.Export;

namespace BendCalc.Desktop.Sheet;

public sealed class SheetLegEdit
{
    [JsonRequired] public string Id { get; set; } = "";
    [JsonRequired] public string Length { get; set; } = "";
    [JsonRequired] public string Basis { get; set; } = "Касания";
    [JsonRequired] public bool AllowZero { get; set; }
}

public sealed class SheetFoldEdit
{
    [JsonRequired] public string Id { get; set; } = "";
    [JsonRequired] public string Radius { get; set; } = "";
    [JsonRequired] public string Turn { get; set; } = "";
    [JsonRequired] public string Quantity { get; set; } = "K";
    [JsonRequired] public string Value { get; set; } = "";
    [JsonRequired] public string Machine { get; set; } = "";
    [JsonRequired] public string Tool { get; set; } = "";
    [JsonRequired] public string Process { get; set; } = "";
    public string MeasurementId { get; set; } = "";
    [JsonRequired] public SheetTableSelection? SavedTable { get; set; }
    [JsonIgnore] public string TableVersion => SavedTable is { } t ? $"{t.ProfileId[..Math.Min(8,t.ProfileId.Length)]} · v{t.ProfileVersion}" : "Нет";
}

public sealed record SheetDraft(string Preset, bool IsDemonstration, string Thickness, string Width, BendConditions Context,
    string Source, string Author, string Date, string ProfileId, string ProfileVersion, string Density, string DensitySource,
    ReportIdentity Identity, IReadOnlyList<SheetLegEdit> Legs, IReadOnlyList<SheetFoldEdit> Folds);
public sealed record SheetDocument(string Format, string RecipeVersion, SheetDraft Draft, CalculationReport? Snapshot);

public static class SheetWorkspace
{
    public const string FileFormat = "bendcalc.sheet-strip";
    public const string RecipeVersion = "1.0.0";
    public static IReadOnlyList<string> Presets { get; }=Array.AsReadOnly(new[]{"L","U","Z","П-образный","Ω"});
    public static IReadOnlyList<string> Bases { get; }=Array.AsReadOnly(new[]{"Касания","Наружная вершина"});
    public static IReadOnlyList<string> Quantities { get; }=Array.AsReadOnly(new[]{"K","BA","BD"});

    internal static readonly JsonSerializerOptions Json=new()
    {
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,RespectRequiredConstructorParameters=true
    };

    public static SheetDocument ReadDocument(JsonElement data)
    {
        SheetDocument doc;
        try { doc=data.Deserialize<SheetDocument>(Json)??throw new FormatException("Неверные данные листового проекта."); }
        catch(JsonException e) { throw new FormatException("У листового проекта отсутствует обязательное поле или нарушен его формат.",e); }
        if(doc.Format!=FileFormat || string.IsNullOrWhiteSpace(doc.RecipeVersion) || doc.Draft is null)
            throw new FormatException("Это не листовой проект BendCalc либо не указана версия методики.");
        doc.Snapshot?.EnsureValid();
        return doc;
    }

    public static SheetDraft Example(string preset)
    {
        int[] turns=preset switch { "L"=>[90],"U"=>[90,90],"Z"=>[90,-90],"П-образный"=>[-90,-90],
            "Ω"=>[90,-90,-90,90],_=>throw new ArgumentException("Неизвестная схема профиля.") };
        return new(preset,true,"2","30",new("demo.sheet","Демонстрация","Полоса 2 мм","Поперёк",
            "Демонстрация","V16","Воздушная"),
            "Демонстрационный пример BendCalc (§7.6, §11.3)","BendCalc","2026-12-13","demo.sheet","1",
            "","",new("","Демонстрационный профиль "+preset,"","",""),
            Enumerable.Range(1,turns.Length+1).Select(i=>new SheetLegEdit { Id=$"A{i}",Length=i%2==1?"40":"60",Basis="Наружная вершина" }).ToArray(),
            turns.Select((t,i)=>new SheetFoldEdit { Id=$"B{i+1}",Radius="2",Turn=t.ToString(CultureInfo.InvariantCulture),Value="0,4" }).ToArray());
    }

    public static BendConditions FoldContext(BendConditions c,SheetFoldEdit f) => c with
    {
        Machine=string.IsNullOrWhiteSpace(f.Machine)?c.Machine:f.Machine.Trim(),
        Tool=string.IsNullOrWhiteSpace(f.Tool)?c.Tool:f.Tool.Trim(),
        Process=string.IsNullOrWhiteSpace(f.Process)?c.Process:f.Process.Trim()
    };
    public static SheetTableQuantity Which(string text) => text switch
    {
        "K"=>SheetTableQuantity.KFactor,"BA"=>SheetTableQuantity.BendAllowance,"BD"=>SheetTableQuantity.BendDeduction,
        _=>throw new FormatException("Выберите одну величину: K, BA или BD.")
    };

    public static SheetStripInput Prepare(SheetDraft d)
    {
        ArgumentNullException.ThrowIfNull(d);
        if(d.Context is null || d.Legs is null || d.Folds is null || d.Folds.Count is <1 or >200 ||
           d.Legs.Count!=d.Folds.Count+1 || d.Legs.Any(l=>l is null) || d.Folds.Any(f=>f is null))
            throw new FormatException("Для n гибов нужны n + 1 полок; максимум 200 гибов.");
        var t=(double)ProfileCalibration.Parse(d.Thickness,"толщина");
        var width=(double?)ProfileCalibration.Optional(d.Width,"ширина");
        var dateOk=DateOnly.TryParseExact(d.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var when);
        if(d.Folds.Any(f=>f.SavedTable is null) && !dateOk)
            throw new FormatException("Укажите дату исходных данных в формате ГГГГ-ММ-ДД.");
        var manual=new ProfileReference(d.ProfileId,d.ProfileVersion,d.Source,d.Author,when,
            d.IsDemonstration?ProfileStatus.Demonstration:ProfileStatus.User);
        var legs=d.Legs.Select(l=>new SheetLeg(l.Id,(double)ProfileCalibration.Parse(l.Length,$"длина {l.Id}"),
            l.Basis switch { "Касания"=>FlangeReference.Tangencies,"Наружная вершина"=>FlangeReference.OutsideVirtualApex,
                _=>throw new FormatException($"Нужна размерная база полки {l.Id}.") },l.AllowZero)).ToImmutableArray();
        var folds=d.Folds.Select(f=>
        {
            var q=Which(f.Quantity);
            var radius=(double)ProfileCalibration.Parse(f.Radius,$"радиус {f.Id}");
            var angle=double.DegreesToRadians((double)ProfileCalibration.Parse(f.Turn,$"поворот {f.Id}"));
            var context=FoldContext(d.Context,f);
            if(f.SavedTable is { } table)
            {
                if(table.Profile is not { Reference:not null } || string.IsNullOrWhiteSpace(table.ProfileId) ||
                    string.IsNullOrWhiteSpace(table.ProfileVersion))
                    throw new FormatException($"Гиб {f.Id}: сохранённая таблица не содержит источника или версии.");
                if(table.Profile.Quantity!=q)
                    throw new ArgumentException($"Гиб {f.Id}: табличная величина не соответствует выбранному способу.");
                return new SheetFold(f.Id,radius,angle,Table:table,Conditions:context);
            }
            var x=(double)ProfileCalibration.Parse(f.Value,$"{f.Quantity} для {f.Id}");
            var reference=string.IsNullOrWhiteSpace(f.MeasurementId)?manual:manual with { Id=f.MeasurementId.Trim() };
            var rule=new SheetRule(reference,context,t,radius,angle,
                q==SheetTableQuantity.KFactor?x:null,q==SheetTableQuantity.BendAllowance?x:null,q==SheetTableQuantity.BendDeduction?x:null);
            return new SheetFold(f.Id,radius,angle,Rule:rule,Conditions:context);
        }).ToImmutableArray();
        DensityRecord? density=null;
        if(!string.IsNullOrWhiteSpace(d.Density))
        {
            // An incomplete mass record is reported by the mass calculation, never by
            // replacing the independently valid flat length with an invalid sheet.
            double rho;
            try { rho=(double)ProfileCalibration.Parse(d.Density,"плотность"); }
            catch(FormatException) { rho=double.NaN; }
            density=new(d.Context.Material,d.Context.Material,d.Context.MaterialState,rho,d.DensitySource,d.ProfileVersion,
                "Собственная запись для полосы", d.IsDemonstration?MaterialDataKind.Demonstration:MaterialDataKind.User);
        }
        return new(t,d.Context,legs,folds,width,density);
    }

    public static CalculationReport Report(SheetDraft d,SheetStripInput input,CalculationOutcome<SheetStripResult> outcome,
        DateTimeOffset time,string appVersion)
    {
        var val=outcome.Value;
        var method=outcome.Method;
        var status=val is null?"Недействительный расчёт листовой развёртки":IsDemonstration(d,val)
            ?"Демонстрационный результат · не для производства":"Развёртка по выбранным методикам · без припусков";
        var fields=new List<ReportItem> { new("Профиль",d.Preset),new("Толщина",Fmt(input.ThicknessMm)),
            new("Ширина",Fmt(input.WidthMm)),new("Материал",input.Conditions.Material+" · "+input.Conditions.MaterialState),
            new("Сечение и ориентация",input.Conditions.Section+" · "+input.Conditions.Orientation),
            new("Общие условия",input.Conditions.Machine+" / "+input.Conditions.Tool+" / "+input.Conditions.Process) };
        fields.AddRange(input.Legs.Select(l=>new ReportItem("Полка "+l.Id,
            Fmt(l.LengthMm)+" · "+(l.Reference==FlangeReference.Tangencies?"по касаниям":"до виртуальных наружных вершин"))));
        if(input.Density is not null)
            fields.Add(new("Заявленная плотность (ввод, кг/м³)",d.Density+" · "+d.DensitySource));
        foreach(var f in input.Folds)
        {
            var c=f.Conditions??input.Conditions;
            var evidence=f.Table is { } tab
                ?$"Таблица {tab.ProfileId} v{tab.ProfileVersion}; {QuantityName(tab.Profile.Quantity)}; {tab.Profile?.Reference?.Source??"источник отсутствует"}"
                :f.Rule is { } rule?$"{RuleValue(rule)}; источник {rule.Profile.Id} v{rule.Profile.Version}, {rule.Profile.Source}"
                :"Метод не задан";
            fields.Add(new("Гиб "+f.Id,$"Rвн {Fmt(f.InsideRadiusMm)}; поворот {Numbers.Raw(double.RadiansToDegrees(f.TurnRad))}°. "+
                $"{c.Machine} / {c.Tool} / {c.Process}. {evidence}."));
        }
        var split=new List<ReportItem>();
        var results=new List<ReportItem>();
        var diagnostics=outcome.Diagnostics.Select(x=>new ReportItem(x.Code+" · "+x.Parameter,x.Reason+" "+x.Correction)).ToList();
        var mass=new List<ReportItem>();
        if(val is not null)
        {
            split.Add(new("Формула",method.Formula));
            split.AddRange(val.Legs.Select(l=>new ReportItem("Прямая "+l.Id,
                $"{Fmt(l.LengthMm)} − {Fmt(l.StartSetbackMm)} − {Fmt(l.EndSetbackMm)} = {Fmt(l.StraightMm)}; X {Fmt(l.StartMm)} – {Fmt(l.EndMm)}")));
            foreach(var z in val.Zones)
            {
                var p=z.Rule.Profile;
                var exact=z.Evidence is { } e
                    ? $" Узлы: {FmtAngle(e.Lower.TurnRad)} → {Numbers.Raw(e.Lower.Value)}, {FmtAngle(e.Upper.TurnRad)} → {Numbers.Raw(e.Upper.Value)}; " +
                      (e.IsInterpolated ? "линейная интерполяция." : "точное совпадение.")
                    : "";
                var condition=z.Rule.Conditions;
                split.Add(new("Зона "+z.Id,$"X {Fmt(z.StartMm)} – {Fmt(z.EndMm)}, линия {Fmt(z.CenterMm)}; BA {Fmt(z.BendAllowanceMm)}, BD {Fmt(z.BendDeductionMm)}. " +
                    $"{RuleValue(z.Rule)}; {z.Method.Id} v{z.Method.Version}; {p.Id} v{p.Version}, {p.Source}, {p.Author}, {p.Date:yyyy-MM-dd}, {EvidenceName(p.Status)}. " +
                    $"{condition.Machine} / {condition.Tool} / {condition.Process}."+exact));
            }
            results.Add(new("Длина развёртки",Fmt(val.FlatLengthMm)));
            results.Add(new("Округлённый вид (отображение)",OutputUnits.Length(val.FlatLengthMm).Display));
            results.Add(new("Припуски","Не включены"));
            if(val.AreaMm2 is double area)
            {
                results.Add(new("Площадь полосы",Numbers.Raw(area)+" мм²"));
                results.Add(new("Площадь (отображение)",OutputUnits.Area(area).Display));
            }
            if(val.MassKg is double kg)
            {
                mass.Add(new("Масса полосы",Numbers.Raw(kg)+" кг"));
                mass.Add(new("Масса (отображение)",OutputUnits.Mass(kg).Display));
            }
            if(val.MassKg.HasValue && val.Density is { } rho) mass.Add(new("Применённая плотность",Numbers.Raw(rho.DensityKgPerM3)+" кг/м³ · "+rho.Source+" · "+rho.Version));
            diagnostics.AddRange(val.MassDiagnostics.Select(x=>new ReportItem(x.Code+" · "+x.Parameter,x.Reason+" "+x.Correction)));
        }
        return new(d.Identity,status,time,appVersion,val is null?null:BuildSketch(val),fields,
            new(method.Name,method.Version,method.Source,method.Applicability),split,results,diagnostics) { Mass=mass };
    }

    public static CalculationReport InvalidDraftReport(SheetDraft d,string message,DateTimeOffset date,string version) =>
        new(d.Identity,"Недействительный расчёт листовой развёртки",date,version,null,
            [new("Профиль",d.Preset),new("Толщина, ввод (мм)",d.Thickness),new("Ширина, ввод (мм)",d.Width),
             new("Материал и состояние",d.Context.Material+" · "+d.Context.MaterialState),
             new("Исходные данные метода",d.Source)],new("Листовая развёртка","1.0.0","BendCalc","Проверка ввода не пройдена."),
             [],[],[new("Ввод",message)]);

    public static bool IsDemonstration(SheetDraft d,SheetStripResult value) => d.IsDemonstration ||
        value.Zones.Any(z=>z.Rule.Profile.Status==ProfileStatus.Demonstration) ||
        value.MassKg.HasValue && value.Density?.Kind==MaterialDataKind.Demonstration;

    private static string RuleValue(SheetRule r)=>r.KFactor is double k?"K = "+Numbers.Raw(k):
        r.BendAllowanceMm is double ba?"BA = "+Fmt(ba):r.BendDeductionMm is double bd?"BD = "+Fmt(bd):"поправка не задана";
    private static string QuantityName(SheetTableQuantity q)=>q switch
    {
        SheetTableQuantity.KFactor=>"K",SheetTableQuantity.BendAllowance=>"BA",SheetTableQuantity.BendDeduction=>"BD",_=>"величина не указана"
    };

    public static byte[] FlatDxf(SheetStripResult v)
    {
        if(v.WidthMm is not double width) throw new ArgumentException("Для DXF прямоугольной развёртки нужна ширина.");
        return DxfExchange.ExportFlatPattern(v.FlatLengthMm,width,v.Zones.Select(z=>z.CenterMm).ToArray(),
            v.Zones.SelectMany(z=>new[]{z.StartMm,z.EndMm}).Where(x=>x>0&&x<v.FlatLengthMm).Distinct().Order().ToArray());
    }

    public static string Fmt(double? n)=>n is double value?Numbers.Raw(value)+" мм":"не задано";
    private static string FmtAngle(double n)=>Numbers.Raw(double.RadiansToDegrees(n))+"°";
    private static string EvidenceName(ProfileStatus status)=>status switch
    {
        ProfileStatus.Demonstration=>"демонстрационный",ProfileStatus.User=>"пользовательский",
        ProfileStatus.Experimental=>"экспериментальный",ProfileStatus.EnterpriseApproved=>"указано утверждение предприятия",
        _=>"неизвестный статус"
    };

    private static ReportSketch BuildSketch(SheetStripResult value)
    {
        var bounds=value.Formed.MaterialBounds;
        var b=new List<ReportSegment>();
        void Add(Segment s,ReportSegmentRole role)
        {
            var r=s.IsArc?ReportSegment.Arc(s.Start.X,s.Start.Y,s.End.X,s.End.Y,s.Radius!.Value,s.Center!.Value.X,
                s.Center.Value.Y,s.SweepRadians):ReportSegment.Line(s.Start.X,s.Start.Y,s.End.X,s.End.Y);
            b.Add(r with { Role=role });
        }
        foreach(var s in value.Formed.Segments) Add(s,ReportSegmentRole.Axis);
        foreach(var s in value.Formed.LeftBoundary.Concat(value.Formed.RightBoundary).Concat(value.Formed.EndCaps))
            Add(s,ReportSegmentRole.Boundary);
        var y=bounds.MinY-Math.Max(value.ThicknessMm*2,(bounds.MaxY-bounds.MinY)*.07);
        var h=value.WidthMm is double w?Math.Max(Math.Min(w,value.FlatLengthMm*.25),value.ThicknessMm):value.ThicknessMm;
        var x=bounds.MinX;
        var end=x+value.FlatLengthMm;
        b.AddRange(new[]{ReportSegment.Line(x,y,end,y),ReportSegment.Line(end,y,end,y-h),
            ReportSegment.Line(end,y-h,x,y-h),ReportSegment.Line(x,y-h,x,y)}
            .Select(s=>s with { Role=ReportSegmentRole.Boundary }));
        foreach(var p in value.Zones.SelectMany(z=>new[]{z.StartMm,z.EndMm}).Distinct())
            b.Add(ReportSegment.Line(x+p,y,x+p,y-h) with { Role=ReportSegmentRole.Auxiliary });
        foreach(var z in value.Zones)
            b.Add(ReportSegment.Line(x+z.CenterMm,y,x+z.CenterMm,y-h) with { Role=ReportSegmentRole.Dimension });
        return new(bounds.MinX,y-h,Math.Max(bounds.MaxX,end),bounds.MaxY,b)
        {
            ProjectionNote = value.WidthMm.HasValue
                ? "Сверху: сформированный профиль. Снизу: развёртка и зоны гиба. Ширина показана условно."
                : "Сверху: сформированный профиль. Снизу: развёртка и зоны гиба. Ширина не задана; высота полосы условна."
        };
    }
}
