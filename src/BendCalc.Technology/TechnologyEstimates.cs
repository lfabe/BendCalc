namespace BendCalc.Technology;

public enum PublishedSheetGrade { Unspecified, Strenx700McD, Strenx700McE }
public enum RollingDirection { Unspecified, Along, Across }
public sealed record PublishedFinishedRadiusInput(PublishedSheetGrade Grade,RollingDirection BendLine,decimal ThicknessMm,
    decimal TurnDegrees,decimal FinishedInsideRadiusMm,bool AsDelivered=false);
public sealed record PublishedFinishedRadiusEstimate(decimal MinimumInsideRadiusMm,decimal ActualInsideRadiusMm,bool MeetsReference);

public enum SheetFamily { MildSteel, Other }
public enum BendProcess { AirV, Bottoming, Coining, Other }
/// <summary>Basis for the 0.77V comparison. No automatic tangent-to-apex conversion.</summary>
public enum FlangeBasis { Unspecified, OutsideVirtualApex, Tangency }
public enum HoleGuideline { ProtolabsOutside90 }
public sealed record MethodEvidence(string Id,string Version,string Source,string Applicability);
public sealed record TechnologyDiagnostic(string Code,string Message);
public sealed record TechnologyOutcome<T>(T? Values,MethodEvidence Method,IReadOnlyList<TechnologyDiagnostic> Diagnostics) where T:class
{
    public bool IsAvailable=>Values is not null;
}
public sealed record AirBendInput(SheetFamily Family,BendProcess Process,decimal TurnDegrees,decimal ThicknessMm,
    decimal OpeningMm,decimal BendLengthMm,decimal TensileStrengthMpa,decimal? AvailableFlangeMm=null,FlangeBasis AvailableFlangeBasis=FlangeBasis.Unspecified);
public sealed record AirBendEstimate(decimal ForceKn,decimal MinimumFlangeMm,decimal ExpectedInnerRadiusMm,decimal NominalOpeningMm);
public sealed record RadiusScope(string Grade,string State,string Orientation,string Tool,BendProcess Process,decimal TurnDegrees);
public sealed record RadiusRule(string Id,string Version,RadiusScope Scope,decimal ThicknessMinMm,decimal ThicknessMaxMm,
    decimal FinishedRadiusFactor,decimal ToolRadiusFactor,decimal OpeningFactor,string Source);
public sealed record RadiusLimitsInput(RadiusScope Scope,decimal ThicknessMm,IReadOnlyList<RadiusRule> Rules);
public sealed record RadiusLimitsEstimate(decimal MinimumFinishedRadiusMm,decimal MinimumToolRadiusMm,decimal MinimumOpeningMm);
public sealed record OutsideHoleInput(decimal CenterToOutsideBendMm,decimal HoleDiameterMm,decimal ThicknessMm,
    decimal TurnDegrees,HoleGuideline Guideline);
public sealed record OutsideHoleEstimate(decimal NearestEdgeDistanceMm,decimal ReferenceMinimumMm,bool MeetsGuideline);
public sealed record FlatHoleInput(decimal CenterToBendLineMm,decimal HoleDiameterMm,decimal BendAllowanceMm);
public sealed record FlatHoleEstimate(decimal SignedGapMm,bool OverlapsZone);

/// <summary>Scope-checked estimates, not a machine approval or validated tooling setting.</summary>
public static class TechnologyEstimates
{
    public static readonly MethodEvidence PublishedRadiusEvidence=new("sheet.radius.ssab.700mcd-e","1.0.0",
        "SSAB Strenx 700MC D/E, Mechanical Properties, footnote 4: https://www.ssab.com/en-us/brands-and-products/strenx/product-offer/700/mc-d-e",
        "Только поставленные SSAB Strenx 700MC D/E в исходном состоянии, 90°, вдоль или поперёк прокатки. Минимальный внутренний радиус детали, не радиус пуансона или настройка станка. Между указанными интервалами не интерполируем.");
    public static readonly MethodEvidence AirEvidence=new("sheet.air.v90","1.0.0",
       "Bystronic: The rules of press brake tool selection; Morgan Rushworth: Tonnage calculator, PDF p.2",
       "Приближение для мягкой стали, воздушной V-гибки на 90°. Полку сравниваем от кромки до виртуальной вершины наружных плоскостей при симметричном опирании на плечи V-матрицы. Оценка не заменяет паспорт и пробные гибы.");
    public static readonly MethodEvidence RadiusEvidence=new("sheet.radius.profile","1.0.0",
       "SSAB: Bending recommendations; документ явно выбранного пользовательского профиля",
       "Множители применяются только при точном совпадении марки, состояния, ориентации, инструмента, поворота и толщины.");
    public static readonly MethodEvidence OutsideEvidence=new("sheet.hole.outside.90","1.0.0",
       "Protolabs Sheet Metal Tolerances, PDF p.5",
       "Пример правила поставщика для расстояния края отверстия до наружной базы гиба 90°, не универсальный норматив.");
    public static readonly MethodEvidence FlatEvidence=new("sheet.hole.flat.zone","1.0.0",
       "Геометрическая модель полосы BendCalc",
       "Круглое отверстие, прямая линия гиба и симметричная полоса гиба шириной BA; не учитывает вытяжку металла.");

    public static TechnologyOutcome<PublishedFinishedRadiusEstimate> PublishedFinishedRadius(PublishedFinishedRadiusInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if(input.Grade is not (PublishedSheetGrade.Strenx700McD or PublishedSheetGrade.Strenx700McE) ||
            input.BendLine is not (RollingDirection.Along or RollingDirection.Across) ||
            Math.Abs(input.TurnDegrees)!=90m || !input.AsDelivered)
            return Block<PublishedFinishedRadiusEstimate>(PublishedRadiusEvidence,"BC-012","Нужно подтвердить материал, исходное состояние, направление и гиб 90°.");
        if(!Length(input.ThicknessMm)||!Length(input.FinishedInsideRadiusMm))
            return Block<PublishedFinishedRadiusEstimate>(PublishedRadiusEvidence,"BC-002","Укажите толщину и внутренний радиус детали в пределах точности ввода.");
        var factor=input.ThicknessMm switch
        {
            >=2m and <=3m=>.8m,
            >=3.01m and <=6m=>1.2m,
            >=6.01m and <=10m=>1.6m,
            _=>0m
        };
        if(factor==0m)
            return Block<PublishedFinishedRadiusEstimate>(PublishedRadiusEvidence,"BC-012","Толщина вне явно указанной области; между интервалами результат не предполагается.");
        var minimum=factor*input.ThicknessMm;
        var meets=input.FinishedInsideRadiusMm>=minimum;
        return new(new(minimum,input.FinishedInsideRadiusMm,meets),PublishedRadiusEvidence,meets
            ?[new("BC-011","Выполнено сравнение внутреннего радиуса. Пригодность оборудования не проверена.")]
            :[new("BC-012","Внутренний радиус детали меньше опубликованного минимума для этих условий.")]);
    }

    public static TechnologyOutcome<AirBendEstimate> AirBend(AirBendInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if(input.Family!=SheetFamily.MildSteel||input.Process!=BendProcess.AirV||Math.Abs(input.TurnDegrees)!=90m)
            return Block<AirBendEstimate>(AirEvidence,"BC-012","Выбранный режим вне области оценки V-гибки.");
        if(!Length(input.ThicknessMm)||!Length(input.OpeningMm)||!Length(input.BendLengthMm)||
           !Bounded(input.TensileStrengthMpa,10_000m) || (input.AvailableFlangeMm is decimal f&&!Length(f)))
            return Block<AirBendEstimate>(AirEvidence,"BC-002","Размеры и Rm должны быть не меньше 0,001; допустимо до шести знаков после запятой.");
        if(input.OpeningMm<5m*input.ThicknessMm)
            return Block<AirBendEstimate>(AirEvidence,"BC-012","Раскрытие V меньше пяти толщин; оценка не применяется.");
        var minimum=.77m*input.OpeningMm;
        var data=new AirBendEstimate(1.42m*input.TensileStrengthMpa*input.ThicknessMm*input.ThicknessMm*
            input.BendLengthMm/(1000m*input.OpeningMm),minimum,.16m*input.OpeningMm,8m*input.ThicknessMm);
        var warnings=new List<TechnologyDiagnostic> { new("BC-011","Оценка не подтверждает допустимость режима или запаса по усилию.") };
        if(input.AvailableFlangeMm is decimal available)
        {
            if(input.AvailableFlangeBasis!=FlangeBasis.OutsideVirtualApex)
                warnings.Add(new("BC-012","Полка не сравнивалась: укажите размер от кромки до виртуальной наружной вершины для симметричного опирания."));
            else if(available<minimum)
                warnings.Add(new("BC-012","Полка короче ориентировочной минимальной для введённого раскрытия."));
        }
        return new(data,AirEvidence,warnings.AsReadOnly());
    }

    public static TechnologyOutcome<RadiusLimitsEstimate> RadiusLimits(RadiusLimitsInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if(!Length(input.ThicknessMm)||!ValidContext(input.Scope)||input.Rules is null||input.Rules.Count>10_000)
            return Block<RadiusLimitsEstimate>(RadiusEvidence,"BC-002","Некорректная область выбора технологического правила.");
        var matched=new List<RadiusRule>();
        foreach(var rule in input.Rules)
        {
            if(rule is null || rule.Scope!=input.Scope)continue;
            if(!Length(rule.ThicknessMinMm)||!Length(rule.ThicknessMaxMm)||rule.ThicknessMinMm>rule.ThicknessMaxMm)
                return Block<RadiusLimitsEstimate>(RadiusEvidence,"BC-012","В совпадающем профиле есть недопустимый диапазон толщин.");
            if(input.ThicknessMm>=rule.ThicknessMinMm&&input.ThicknessMm<=rule.ThicknessMaxMm) matched.Add(rule);
        }
        if(matched.Count!=1) return Block<RadiusLimitsEstimate>(RadiusEvidence,"BC-012",matched.Count==0?
            "Нет правила для заданных материала, инструмента и толщины.":"Диапазоны источников пересекаются; выберите однозначное правило.");
        var match=matched[0];
        if(!Reference(match.Source)||!Reference(match.Id)||!Reference(match.Version)||
            !Factor(match.FinishedRadiusFactor)||!Factor(match.ToolRadiusFactor)||!Factor(match.OpeningFactor))
            return Block<RadiusLimitsEstimate>(RadiusEvidence,"BC-012","Недопустимые множители или не указан источник.");
        var method=RadiusEvidence with { Source=match.Source+" ["+match.Id+" / "+match.Version+"]" };
        return new(new(match.FinishedRadiusFactor*input.ThicknessMm,match.ToolRadiusFactor*input.ThicknessMm,
            match.OpeningFactor*input.ThicknessMm),method,[new("BC-011","Источник и применимость к процессу указаны пользователем; станочная готовность не проверяется.")]);
    }

    public static TechnologyOutcome<OutsideHoleEstimate> OutsideHoleEdge(OutsideHoleInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if(input.Guideline!=HoleGuideline.ProtolabsOutside90 || Math.Abs(input.TurnDegrees)!=90m)
            return Block<OutsideHoleEstimate>(OutsideEvidence,"BC-012","Выбранное правило относится к наружной базе гиба 90°.");
        if(!Length(input.HoleDiameterMm)||!Length(input.ThicknessMm)||!Length(input.CenterToOutsideBendMm))
            return Block<OutsideHoleEstimate>(OutsideEvidence,"BC-002","Нужны корректные размеры отверстия, толщины и расстояния.");
        var edge=input.CenterToOutsideBendMm-input.HoleDiameterMm/2m;
        var threshold=4m*input.ThicknessMm;
        return new(new(edge,threshold,edge>=threshold),OutsideEvidence,edge<threshold?
            [new("BC-012","Расстояние края меньше выбранной рекомендации.")]:[]);
    }

    public static TechnologyOutcome<FlatHoleEstimate> FlatHoleGap(FlatHoleInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if((input.CenterToBendLineMm!=0m&&!Length(input.CenterToBendLineMm)) || !Length(input.HoleDiameterMm)||!Length(input.BendAllowanceMm))
            return Block<FlatHoleEstimate>(FlatEvidence,"BC-002","Неверное расстояние на развёртке.");
        var gap=input.CenterToBendLineMm-(input.HoleDiameterMm+input.BendAllowanceMm)/2m;
        return new(new(gap,gap<0),FlatEvidence,gap<0?[new("BC-008","Отверстие пересекает объявленную зону гиба.")]:[]);
    }

    private static TechnologyOutcome<T> Block<T>(MethodEvidence evidence,string code,string message) where T:class =>
        new(null,evidence,[new(code,message)]);
    // A bounded fixed-point input domain keeps all threshold algebra exact and
    // prevents a positive empirical force from underflowing to zero in decimal.
    private static bool Bounded(decimal value,decimal max)=>value>=.001m&&value<=max&&decimal.Round(value,6)==value;
    private static bool Length(decimal value)=>Bounded(value,1_000_000m);
    private static bool Factor(decimal value)=>Bounded(value,1000m);
    private static bool Reference(string? value)=>value is { Length:>0 and <=512 }&&!string.IsNullOrWhiteSpace(value)&&!value.Any(char.IsControl);
    private static bool ValidContext(RadiusScope? scope)=>scope is not null&&Reference(scope.Grade)&&Reference(scope.State)&&
        Reference(scope.Orientation)&&Reference(scope.Tool)&&Enum.IsDefined(scope.Process)&&scope.TurnDegrees is >0 and <180m;
}
