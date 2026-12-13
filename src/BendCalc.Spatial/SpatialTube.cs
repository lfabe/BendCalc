namespace BendCalc.Spatial;

public readonly record struct Point3(double X,double Y,double Z)
{
    public static Point3 operator +(Point3 a,Point3 b)=>new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
    public static Point3 operator -(Point3 a,Point3 b)=>new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
    public static Point3 operator *(Point3 a,double k)=>new(a.X*k,a.Y*k,a.Z*k);
    public double Dot(Point3 b)=>X*b.X+Y*b.Y+Z*b.Z;
    public Point3 Cross(Point3 b)=>new(Y*b.Z-Z*b.Y,Z*b.X-X*b.Z,X*b.Y-Y*b.X);
    public double Magnitude=>double.Hypot(double.Hypot(X,Y),Z);
}
public abstract record TubeEnvelope;
public sealed record RoundTubeEnvelope(double OutsideDiameterMm,double WallMm) : TubeEnvelope;
public sealed record ProfileTubeEnvelope(double WidthMm,double HeightMm,string SectionId) : TubeEnvelope;
public abstract record TubeElement(string Id);
public sealed record TubeStraight(string Id,double LengthMm) : TubeElement(Id);
public sealed record TubeBend(string Id,double CenterRadiusMm,double TurnRad,double PlaneRollRad) : TubeElement(Id);
public sealed record SpatialTubeInput(Point3 Origin,Point3 InitialTangent,Point3 InitialPlaneNormal,
    TubeEnvelope Section,IReadOnlyList<TubeElement> Elements);
public sealed record TubeSegment(string Id,Point3 Start,Point3 End,Point3 StartTangent,Point3 EndTangent,Point3 PlaneNormal,
    double LengthMm,Point3? Center,double? CenterRadiusMm,double? TurnRad,double? PlaneRollRad);
public sealed record SpatialDiagnostic(string Code,string ElementId,string Message);
public enum SpatialClearance { NotChecked, ProvenClear, Indeterminate }
public sealed record SpatialTubeResult(bool IsValid,double? TotalLengthMm,SpatialClearance Clearance,
    IReadOnlyList<TubeSegment> Segments,IReadOnlyList<SpatialDiagnostic> Diagnostics);

/// <summary>
/// Analytical spatial centreline. Clearance uses disjoint conservative non-adjacent swept-envelope boxes.
/// Neighboring bends are conservatively marked indeterminate; this is not process, tooling or deformation verification.
/// </summary>
public static class SpatialTube
{
    private const double MinLength=1e-6;
    private const double MaxCoordinate=1e9;
    private const int MaxElements=512;
    public static SpatialTubeResult Build(SpatialTubeInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        static SpatialTubeResult Fail(string code,string id,string message) =>
            new(false,null,SpatialClearance.NotChecked,[],[new(code,id,message)]);
        if (!PointValid(input.Origin) || !PointValid(input.InitialTangent) || !PointValid(input.InitialPlaneNormal))
            return Fail("BC-002","","Некорректная исходная пространственная система координат.");
        if (!TryUnit(input.InitialTangent,out var tangent) || !TryUnit(input.InitialPlaneNormal,out var inNormal) ||
            Math.Abs(tangent.Dot(inNormal))>1e-10 || !TryUnit(inNormal-tangent*inNormal.Dot(tangent),out var normal))
            return Fail("BC-006","","Исходные касательная и нормаль должны быть ненулевыми и взаимно перпендикулярными.");
        double bound;
        switch(input.Section)
        {
            case RoundTubeEnvelope round when LengthValid(round.OutsideDiameterMm) &&
                  LengthValid(round.WallMm) && round.WallMm<round.OutsideDiameterMm/2:
                bound=round.OutsideDiameterMm/2; break;
            case ProfileTubeEnvelope profile when LengthValid(profile.WidthMm) && LengthValid(profile.HeightMm) &&
                  !string.IsNullOrWhiteSpace(profile.SectionId): bound=double.Hypot(profile.WidthMm,profile.HeightMm)/2; break;
            default: return Fail("BC-002","","Недопустимое сечение или толщина стенки трубы.");
        }

        if (input.Elements is null || input.Elements.Count is <1 or >MaxElements)
            return Fail("BC-001","","Цепочка пуста или превышает допустимое число элементов.");
        var segments=new List<TubeSegment>();
        var boxes=new List<Box>();
        var identifiers=new HashSet<string>(StringComparer.Ordinal);
        var point=new Point3();
        var total=0d;
        foreach(var element in input.Elements)
        {
            if(element is null || string.IsNullOrWhiteSpace(element.Id) || element.Id.Length>64 || !identifiers.Add(element.Id))
                return Fail("BC-001",element?.Id??"","Не заполнен или повторяется идентификатор участка.");

            TubeSegment segment;
            Box box;
            switch(element)
            {
                case TubeStraight s when LengthValid(s.LengthMm):
                    var end=point+tangent*s.LengthMm;
                    segment=new(s.Id,point,end,tangent,tangent,normal,s.LengthMm,null,null,null,null);
                    box=Box.Of(point,end);
                    break;
                case TubeBend arc when LengthValid(arc.CenterRadiusMm) && arc.CenterRadiusMm>bound &&
                     double.IsFinite(arc.TurnRad) && Math.Abs(arc.TurnRad)>1e-9 && Math.Abs(arc.TurnRad)<=Math.PI &&
                     double.IsFinite(arc.PlaneRollRad) && Math.Abs(arc.PlaneRollRad)<=Math.Tau:
                    if (!TryUnit(Rotate(normal,tangent,arc.PlaneRollRad),out var bendNormal))
                        return Fail("BC-013",arc.Id,"Не удалось определить плоскость гиба.");
                    var center=point+bendNormal.Cross(tangent)*(Math.Sign(arc.TurnRad)*arc.CenterRadiusMm);
                    var radial=point-center;
                    var arcEnd=center+Rotate(radial,bendNormal,arc.TurnRad);
                    if (!TryUnit(Rotate(tangent,bendNormal,arc.TurnRad),out var endTangent))
                        return Fail("BC-013",arc.Id,"Не удалось определить касательную после гиба.");
                    segment=new(arc.Id,point,arcEnd,tangent,endTangent,bendNormal,
                        arc.CenterRadiusMm*Math.Abs(arc.TurnRad),center,arc.CenterRadiusMm,arc.TurnRad,arc.PlaneRollRad);
                    box=ArcBox(center,radial,bendNormal.Cross(radial),arc.TurnRad,point,arcEnd);
                    break;
                case TubeBend: return Fail("BC-003",element.Id,"Радиус, разворот или поворот плоскости вне области модели.");
                default: return Fail("BC-002",element.Id,"Недопустимый прямой участок.");
            }
            if (!PointValid(segment.End) || (segment.End-segment.Start).Magnitude<MinLength)
                return Fail("BC-013",element.Id,"Потеря разрешения геометрии или выход за диапазон координат.");
            total+=segment.LengthMm;
            if(!LengthValid(total) && !(total>MaxElementLength && total<=MaxCoordinate))
                return Fail("BC-013",element.Id,"Итоговая длина вне допустимого диапазона.");
            segments.Add(segment);
            boxes.Add(box.Expand(bound+1e-8));
            point=segment.End; tangent=segment.EndTangent; normal=segment.PlaneNormal;
        }
        var diagnostics=new List<SpatialDiagnostic>();
        var unresolved=false;
        for(var i=0;i+1<segments.Count;i++)
        {
            if (segments[i].TurnRad is null || segments[i+1].TurnRad is null) continue;
            unresolved=true;
            if(diagnostics.Count<24) diagnostics.Add(new("BC-013",segments[i+1].Id,
                $"Для смежных гибов {segments[i].Id} и {segments[i+1].Id} не подтверждён просвет за пределами общей касательной секции."));
        }
        for(var i=0;i<boxes.Count;i++)
        for(var j=i+2;j<boxes.Count;j++)
        {
            if(!boxes[i].Intersects(boxes[j])) continue;
            unresolved=true;
            if(diagnostics.Count<24) diagnostics.Add(new("BC-008",segments[j].Id,
              $"Габаритные объёмы несоседних участков {segments[i].Id} и {segments[j].Id} совпадают частично; просвет не подтверждён."));
        }
        var world=new List<TubeSegment>(segments.Count);
        foreach(var segment in segments)
        {
            var start=segment.Start+input.Origin;
            var end=segment.End+input.Origin;
            Point3? center=segment.Center is Point3 c?c+input.Origin:null;
            if(!PointValid(start)||!PointValid(end)||(center is Point3 projected&&!PointValid(projected)) ||
               (end-start).Magnitude==0)
                return Fail("BC-013",segment.Id,"Траектория не представима в заданной мировой системе координат.");
            world.Add(segment with { Start=start,End=end,Center=center });
        }
        return new(true,total,unresolved?SpatialClearance.Indeterminate:SpatialClearance.ProvenClear,world.AsReadOnly(),diagnostics.AsReadOnly());
    }

    private const double MaxElementLength=1e7;
    private static bool LengthValid(double n)=>double.IsFinite(n)&&n is >=MinLength and <=MaxElementLength;
    private static bool PointValid(Point3 p)=>p.X is >=-MaxCoordinate and <=MaxCoordinate &&
        p.Y is >=-MaxCoordinate and <=MaxCoordinate && p.Z is >=-MaxCoordinate and <=MaxCoordinate;
    private static bool TryUnit(Point3 p,out Point3 unit)
    {
        var n=p.Magnitude;
        if (!double.IsFinite(n) || n<1e-14) { unit=default; return false; }
        unit=p*(1/n);return true;
    }
    private static Point3 Rotate(Point3 p,Point3 n,double angle)
    {
        var (s,c)=Math.SinCos(angle);
        return p*c+n.Cross(p)*s+n*(n.Dot(p)*(1-c));
    }
    private static Box ArcBox(Point3 c,Point3 a,Point3 b,double q,Point3 start,Point3 end)
    {
        var box=Box.Of(start,end);
        var lo=Math.Min(0,q); var hi=Math.Max(0,q);
        foreach(var extremum in new[]{Math.Atan2(b.X,a.X),Math.Atan2(b.Y,a.Y),Math.Atan2(b.Z,a.Z)})
        for(var k=-2;k<=2;k++)
        {
            var angle=extremum+k*Math.PI;
            if(angle<lo||angle>hi) continue;
            var (s,cos)=Math.SinCos(angle);
            box=box.Extend(c+a*cos+b*s);
        }
        return box;
    }
    private readonly record struct Box(Point3 Min,Point3 Max)
    {
        public static Box Of(Point3 a,Point3 b) => new(
            new(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Min(a.Z,b.Z)),
            new(Math.Max(a.X,b.X),Math.Max(a.Y,b.Y),Math.Max(a.Z,b.Z)));
        public Box Extend(Point3 p) => new(Of(Min,p).Min,Of(Max,p).Max);
        public Box Expand(double v) => new(
            new(Math.BitDecrement(Min.X-v),Math.BitDecrement(Min.Y-v),Math.BitDecrement(Min.Z-v)),
            new(Math.BitIncrement(Max.X+v),Math.BitIncrement(Max.Y+v),Math.BitIncrement(Max.Z+v)));
        public bool Intersects(Box b) => Min.X<=b.Max.X&&Max.X>=b.Min.X&&Min.Y<=b.Max.Y&&Max.Y>=b.Min.Y&&Min.Z<=b.Max.Z&&Max.Z>=b.Min.Z;
    }
}
