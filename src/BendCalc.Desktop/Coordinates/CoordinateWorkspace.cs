using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using BendCalc.Application;
using BendCalc.Desktop.Presentation;
using BendCalc.Geometry;
using BendCalc.Infrastructure.Projects;

namespace BendCalc.Desktop.Coordinates;

public sealed record CoordinateRowValue(string Name,string Expression);
public sealed record CoordinateSaved(string Format, CoordinateRequest Request, CoordinateTemplateSnapshot? Template,
    IReadOnlyList<CoordinateRowValue> Overrides, string? SavedLength, bool IsPartial, string GeometryVersion,
    OutputReading? DisplaySnapshot=null);

public static class CoordinateWorkspace
{
    public const string Version="1.0.0";
    public const string ProjectFormat="bendcalc.coordinates";
    private static readonly ExpressionEngine Expression=new();

    internal static readonly JsonSerializerOptions Json=new() {
        RespectRequiredConstructorParameters=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
    };

    public static CoordinateSaved ReadProject(JsonElement data)
    {
        Require(data,"Format","Request","Template","Overrides","SavedLength","IsPartial","GeometryVersion");
        var request=data.GetProperty("Request");
        CheckRequest(request);
        var template=data.GetProperty(nameof(CoordinateSaved.Template));
        var overrides=data.GetProperty(nameof(CoordinateSaved.Overrides));
        if(overrides.ValueKind!=JsonValueKind.Array)
            throw new FormatException("Нет списка переопределений координатного проекта.");
        if(template.ValueKind!=JsonValueKind.Null)
        {
            _=ReadTemplate(template);
            if(!JsonElement.DeepEquals(request,template.GetProperty(nameof(CoordinateTemplateSnapshot.Example))))
                throw new FormatException("Исходная геометрия проекта и эталон встроенного шаблона различаются.");
        }
        else if(overrides.GetArrayLength()!=0)
            throw new FormatException("Переопределения без снимка шаблона не применяются.");
        return data.Deserialize<CoordinateSaved>(Json)??throw new FormatException("Нет координатного проекта.");
    }

    public static CoordinateTemplateSnapshot ReadTemplate(JsonElement data)
    {
        Require(data,"SchemaVersion","Id","Version","Name","Example","Parameters","Bindings");
        CheckRequest(data.GetProperty("Example"));
        foreach(var p in data.GetProperty("Parameters").EnumerateArray())
            Require(p,"Name","Dimension","Expression","Minimum","Maximum");
        foreach(var b in data.GetProperty("Bindings").EnumerateArray())
            Require(b,"Name","Field","StepId","AtStart");
        return data.Deserialize<CoordinateTemplateSnapshot>(Json)??throw new FormatException("Нет определения шаблона.");
    }

    private static void Require(JsonElement v,params string[] keys)
    {
        if(v.ValueKind!=JsonValueKind.Object || keys.Any(k=>!v.TryGetProperty(k,out _)))
            throw new FormatException("Если поле отсутствует, числовое значение по умолчанию не применяется.");
    }

    private static void CheckRequest(JsonElement r)
    {
        static void Point(JsonElement v)=>Require(v,"X","Y");
        static void CheckPointOrNull(JsonElement v) { if(v.ValueKind!=JsonValueKind.Null)Point(v); }
        Require(r,"Section","Origin","HeadingRadians","Symmetry","Reverse","Closed","Pins","Steps");
        Point(r.GetProperty("Origin"));
        var section=r.GetProperty("Section");Require(section,"Kind","Size","Height","OrientationRadians");
        var symmetry=r.GetProperty("Symmetry");
        if(symmetry.ValueKind!=JsonValueKind.Null)
        {
            Require(symmetry,"Origin","HeadingRadians","AppendReversed");
            Point(symmetry.GetProperty("Origin"));
        }
        foreach(var step in r.GetProperty("Steps").EnumerateArray())
        {
            Require(step,"Id","Kind","End","LengthMm","RadiusMm","SweepRadians","Basis","Branch","Label","Included");
            CheckPointOrNull(step.GetProperty("End"));
        }
        var pins=r.GetProperty("Pins");
        if(pins.ValueKind!=JsonValueKind.Null)
            foreach(var pin in pins.EnumerateArray())Require(pin,"Id","X","Y","AtStart","HeadingRadians");
    }

    public static CoordinateRequest Example()=>new(
        [new("leg",CoordinateKind.Line,new(0,-56)),new("turn",CoordinateKind.Fillet,RadiusMm:6),
         new("bridge",CoordinateKind.Line,new(46,-56))], Section.Round(6), new(0,0),
        Symmetry:new(new(46,0),Math.PI/2), Pins:[new("mirror/leg",92,0)]);

    public static CoordinateTemplateSnapshot ExampleTemplate(Guid id)=>new(id,1,"Скоба с ведущей высотой",Example(),
        [new("Y",CoordinateDimension.Length,"-56 mm",-90,-30)],
        [new("Y",CoordinateField.EndY,"leg"),new("Y",CoordinateField.EndY,"bridge")]);

    public static CoordinatePublication Open(CoordinateTemplateSnapshot snapshot)
    {
        if(snapshot is null || snapshot.Parameters is null || snapshot.Bindings is null)
            return new(null,[new("BC-001","template","Параметры и привязки отсутствуют.","Откройте полное определение шаблона.")]);
        if(snapshot.SchemaVersion!=CoordinateTemplate.CurrentSchema)
            return new(null,[new("BC-016","template","Схема шаблона не поддерживается.","Используйте совместимую версию; сохранённые данные оставлены без изменений.")]);
        var (values,issues)=Read(snapshot.Parameters,[]);
        return issues.Count==0?CoordinateTemplate.Open(snapshot,values):new(null,issues);
    }

    public static GeometryOutcome Evaluate(CoordinateTemplateSnapshot snapshot,IReadOnlyList<CoordinateRowValue> overrides)
    {
        var publication=Open(snapshot);
        if(publication.Template is not { } template) return new(null,publication.Diagnostics);
        var (values,issues)=Read(snapshot.Parameters,overrides);
        return issues.Count==0?template.Solve(values):new(null,issues);
    }

    private static (CoordinateValue[] Values,IReadOnlyList<GeometryDiagnostic> Issues) Read(
        IReadOnlyList<CoordinateParameter> common,IReadOnlyList<CoordinateRowValue> overrides)
    {
        if(common.Count>ExpressionEngine.MaxFieldsPerLayer || overrides is null ||
            overrides.Count>ExpressionEngine.MaxFieldsPerLayer ||
            common.Any(p=>p is null || p.Name is null || !Enum.IsDefined(p.Dimension)) ||
            overrides.Any(p=>p is null || p.Name is null))
            return ([],[new("BC-009","parameters","Некорректный набор параметров или исполнений.","Проверьте имена, размерности и количество строк.")]);
        if(common.Select(x=>x.Name).Distinct(StringComparer.Ordinal).Count()!=common.Count)
            return ([],[new("BC-009","parameters","Повторяющееся имя.","У каждого параметра должно быть своё имя.")]);
        var dims=common.ToDictionary(p=>p.Name,p=>p.Dimension,StringComparer.Ordinal);
        var extra=overrides.FirstOrDefault(p=>!dims.ContainsKey(p.Name));
        if(extra is not null)
            return ([],[new("BC-009",extra.Name,"Неизвестное переопределение.","Выберите параметр из определения шаблона.")]);
        var evaluated=Expression.Evaluate(common.Select(p=>new ExpressionField(p.Name,p.Expression,Unit(p.Dimension))).ToArray(),
            overrides.Select(p=>new ExpressionField(p.Name,p.Expression,Unit(dims[p.Name]))).ToArray());
        return evaluated.Success
            ?(evaluated.Values.Select(pair=>new CoordinateValue(pair.Key,dims[pair.Key],pair.Value.Magnitude)).ToArray(),[])
            :([],evaluated.Diagnostics.Select(p=>new GeometryDiagnostic(p.Code,p.Field,p.Message,
                "Проверьте выражение и его единицы. Измените только исходный параметр, а не длину результата.")).ToArray());
    }

    private static UnitDimension Unit(CoordinateDimension d)=>d switch
    {
        CoordinateDimension.Length=>UnitDimension.Length,CoordinateDimension.Angle=>UnitDimension.Angle,
        _=>UnitDimension.Scalar
    };
}

public sealed record CoordinateArchiveEntry(CoordinateTemplateSnapshot Snapshot,string Fingerprint);

/// <summary>Exact user-local file versions. Catalog changes never alter embedded project snapshots.</summary>
public sealed class CoordinateArchive(string folder)
{
    private readonly string root=Path.GetFullPath(folder);
    private readonly ProjectStore store=new();

    private string FileAt(Guid id,int version)
    {
        if(id==Guid.Empty || version is <1 or >999_999) throw new ArgumentException("Некорректные ID или версия шаблона.");
        return Path.Combine(root,"coordinate-"+id.ToString("N")+"-v"+version.ToString("D6",CultureInfo.InvariantCulture)+".bcproj");
    }

    public IReadOnlyList<(Guid Id,int Version)> Index()
    {
        if(!Directory.Exists(root)) return [];
        var list=new List<(Guid Id,int Version)>();
        foreach(var file in Directory.EnumerateFiles(root,"coordinate-*-v*.bcproj"))
        {
            var name=Path.GetFileNameWithoutExtension(file);
            if(name.Length==51 && name.StartsWith("coordinate-",StringComparison.Ordinal) &&
               name.AsSpan(43,2).SequenceEqual("-v") && Guid.TryParseExact(name.AsSpan(11,32),"N",out var id) &&
               int.TryParse(name.AsSpan(45,6),NumberStyles.None,CultureInfo.InvariantCulture,out int ver) &&
               id!=Guid.Empty&&ver>0) list.Add((id,ver));
        }
        return list.Distinct().OrderBy(x=>x.Id).ThenByDescending(x=>x.Version).ToArray();
    }

    public CoordinateArchiveEntry Open(Guid id,int version)
    {
        var saved=store.Open(FileAt(id,version));
        if(saved.ProjectId!=id) throw new FormatException("ID записи не соответствует каталогу.");
        try
        {
            var local=CoordinateWorkspace.ReadTemplate(saved.Data);
            if(local.Id!=id || local.Version!=version) throw new FormatException("Версия шаблона не соответствует каталогу.");
            return new(local,saved.Fingerprint);
        }
        catch(Exception e) when(e is JsonException or InvalidOperationException) { throw new FormatException("Шаблон повреждён или не поддерживается.",e); }
    }

    public CoordinateArchiveEntry Publish(CoordinateTemplateSnapshot draft,CoordinateArchiveEntry? prior=null)
    {
        var tested=CoordinateWorkspace.Open(draft);
        if(tested.Template is not { } template)
            throw new ArgumentException(string.Join(Environment.NewLine,tested.Diagnostics.Select(x=>$"{x.Code}: {x.Message} {x.Hint}")));
        var s=template.Snapshot;
        if(prior is null)
        {
            if(s.Version!=1 || Index().Any(e=>e.Id==s.Id)) throw new ProjectConflictException("Новый шаблон должен иметь собственный ID и версию 1.");
        }
        else
        {
            var old=Open(prior.Snapshot.Id,prior.Snapshot.Version);
            if(old.Fingerprint!=prior.Fingerprint || old.Snapshot.Id!=s.Id || old.Snapshot.Version+1!=s.Version ||
               Index().Any(e=>e.Id==s.Id && e.Version>=s.Version))
                throw new ProjectConflictException("Шаблон уже изменился. Откройте последнюю версию или создайте новый шаблон.");
        }
        Directory.CreateDirectory(root);
        var saved=store.Create(FileAt(s.Id,s.Version),s.Id,JsonSerializer.SerializeToElement(s,CoordinateWorkspace.Json));
        return new(s,saved.Fingerprint);
    }
}
