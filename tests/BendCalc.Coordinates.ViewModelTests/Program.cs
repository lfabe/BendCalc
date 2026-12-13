using BendCalc.Desktop.Coordinates;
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
