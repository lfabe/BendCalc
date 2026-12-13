using BendCalc.Desktop.Coordinates;
using BendCalc.Desktop.Presentation;
using BendCalc.Geometry;
using BendCalc.Infrastructure.Projects;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

var folder=Directory.CreateTempSubdirectory("bendcalc-coordinates-app-");
try
{
    var library=new CoordinateArchive(folder.FullName);
    var id=Guid.NewGuid();
    var d=CoordinateWorkspace.ExampleTemplate(id);
    var initial=library.Publish(d);
    Near(180+6*Math.PI,CoordinateWorkspace.Evaluate(d,[]).Model!.Length);
    var control=CoordinateWorkspace.Evaluate(d,[new("Y","-60 mm")]);
    Near(188+6*Math.PI,control.Model!.Length);
    Near(92,control.Model.Segments[^1].End.X);
    Near(0,control.Model.Segments[^1].End.Y);
    foreach(var expression in new[]{"-999 mm","Y","-60 kg","45","(-60 mm)/0","system(-60 mm)"})
        Check(CoordinateWorkspace.Evaluate(d,[new("Y",expression)]).Model is null);
    Check(CoordinateWorkspace.Evaluate(d,[new("unknown","1 mm")]).Diagnostics.First().Code=="BC-009");
    Check(CoordinateWorkspace.Open(d with { SchemaVersion=2 }).Diagnostics.First().Code=="BC-016");
    var next=library.Publish(d with { Version=2,Name="Изменённое название" },initial);
    Equal(2,next.Snapshot.Version);
    Equal(d.Name,library.Open(id,1).Snapshot.Name);
    Equal(2,library.Index().Count);
    Equal(2,library.Index()[0].Version);
    Throws<ProjectConflictException>(()=>library.Publish(d with { Version=2 },initial));
    Throws<ProjectConflictException>(()=>library.Publish(d with { Version=3 },next with { Fingerprint=new string('0',64) }));
    Throws<ArgumentException>(()=>library.Publish(d with { Version=3,Parameters=[new("Y",CoordinateDimension.Length,"-57 mm")] },next));
    var app=new CoordinateSaved(CoordinateWorkspace.ProjectFormat,d.Example,initial.Snapshot,[new("Y","-60 mm")],
        control.Model.Length.ToString("R",CultureInfo.InvariantCulture),false,CoordinateWorkspace.Version);
    var path=Path.Combine(folder.FullName,"проект.coordinate.bcproj");
    var store=new ProjectStore();
    store.Create(path,Guid.NewGuid(),JsonSerializer.SerializeToElement(app,CoordinateWorkspace.Json));
    var reopen=CoordinateWorkspace.ReadProject(store.Open(path).Data);
    Equal(1,reopen.Template!.Version);
    Near(control.Model.Length,CoordinateWorkspace.Evaluate(reopen.Template,reopen.Overrides).Model!.Length);
    var falseRequest=new CoordinateRequest([new("different",CoordinateKind.Line,new(30,0),Included:false)],Section.Round(6),new());
    Throws<FormatException>(()=>CoordinateWorkspace.ReadProject(JsonSerializer.SerializeToElement(app with { Request=falseRequest },CoordinateWorkspace.Json)));
    Throws<FormatException>(()=>CoordinateWorkspace.ReadProject(JsonSerializer.SerializeToElement(app with { Template=null },CoordinateWorkspace.Json)));
    var json=JsonNode.Parse(JsonSerializer.Serialize(initial.Snapshot,CoordinateWorkspace.Json))!.AsObject();
    json.Remove("SchemaVersion");
    Throws<FormatException>(()=>CoordinateWorkspace.ReadTemplate(JsonSerializer.SerializeToElement(json)));
    json["SchemaVersion"]=1;
    json["Example"]!["Steps"]![0]!.AsObject().Remove("Included");
    Throws<FormatException>(()=>CoordinateWorkspace.ReadTemplate(JsonSerializer.SerializeToElement(json)));
    var initialLength = control.Model.Length;
    var format=new OutputFormat(OutputLengthUnit.Inch,OutputAngleUnit.Radian,OutputMassUnit.Gram,3,OutputSeparator.Point);
    var rounded=format.Length(initialLength);
    Equal(initialLength,rounded.InternalValue);
    Equal("8.144 дюйм",rounded.Display);
    Equal("1.571 рад",format.Angle(Math.PI/2).Display);
    Equal("1230.000 г",format.Mass(1.23).Display);
    Equal("100.000 дюйм²",format.Area(64516).Display);
    Equal("2,540 см",(format with{LengthUnit=OutputLengthUnit.Centimeter,Separator=OutputSeparator.Comma}).Length(25.4).Display);
    Equal("0.000 г",format.Mass(-1e-11).Display);
    Equal("38.250",format.Scalar(38.25,"").Display);
    Equal("18.250 кН",format.Scalar(18.25,"кН").Display);
    var displayCopy=CoordinateWorkspace.ReadProject(JsonSerializer.SerializeToElement(app with { DisplaySnapshot=rounded },CoordinateWorkspace.Json));
    Equal(rounded,displayCopy.DisplaySnapshot!);
    Equal(app.SavedLength,displayCopy.SavedLength);
    Near(initialLength,CoordinateWorkspace.Evaluate(displayCopy.Template!,displayCopy.Overrides).Model!.Length);
    Check(format.Mass(double.MaxValue) is { ConvertedValue:null, RoundedValue:null, InternalValue:double.MaxValue });
    Check(format.Length(double.Epsilon) is { ConvertedValue:null, RoundedValue:null, InternalValue:double.Epsilon });
    Throws<ArgumentException>(()=>(format with { DecimalPlaces=11 }).Length(1));
    int changes=0;
    void Notice()=>changes++;
    OutputUnits.Changed+=Notice;
    OutputUnits.Choose(format);
    OutputUnits.Choose(format with{});
    Check(changes==1 && OutputUnits.Length(initialLength)==rounded);
    var before=CoordinateWorkspace.Evaluate(reopen.Template!,reopen.Overrides).Model!;
    Equal(initialLength,before.Length);
    OutputUnits.Choose(OutputFormat.Default);
    OutputUnits.Changed-=Notice;
    Console.WriteLine("PASS: exact expression integration, wrong inputs fail, local catalog revisions, stale conflicts, round-trip snapshot.");
}
finally { folder.Delete(recursive:true); }
static void Check(bool b) { if(!b) throw new Exception("Coordinate integration assertion failed."); }
static void Near(double x,double y)=>Check(Math.Abs(x-y)<1e-10);
static void Equal<T>(T x,T y)=>Check(EqualityComparer<T>.Default.Equals(x,y));
static void Throws<T>(Action f) where T:Exception
{
    try { f(); } catch(T) { return; }
    throw new Exception("Expected "+typeof(T).Name);
}
