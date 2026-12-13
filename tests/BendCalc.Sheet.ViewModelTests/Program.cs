using BendCalc.Calculations;
using BendCalc.Desktop.Sheet;
using BendCalc.Desktop.Presentation;
using BendCalc.Infrastructure.Export;
using BendCalc.Infrastructure.Projects;
using BendCalc.Reports.Pdf;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;

var temps=Directory.CreateTempSubdirectory("bendcalc-sheet-viewmodel-");
try
{
    var date=new DateTimeOffset(2026,12,13,10,0,0,TimeSpan.Zero);
    foreach(string template in SheetWorkspace.Presets)
    {
        var d=SheetWorkspace.Example(template);
        var input=SheetWorkspace.Prepare(d);
        var outcome=SheetStrip.Calculate(input);
        var result=outcome.Value??throw new Exception(template+": "+string.Join(";",outcome.Diagnostics.Select(x=>x.Reason)));
        var expected=input.Legs.Sum(x=>x.LengthMm)+input.Folds.Length*(1.4*Math.PI-8.0);
        Near(expected,result.FlatLengthMm);
        Near(30*expected,result.AreaMm2!.Value);
        Check(result.MassKg is null);
        var report=SheetWorkspace.Report(d,input,outcome,date,"1.0.0");
        Check(report.Status.StartsWith("Демонстрационный",StringComparison.Ordinal));
        var svg=HtmlReport.Render(report);
        Check(svg.Contains("Развёртка",StringComparison.Ordinal));
        Check(svg.Contains("Сверху: сформированный профиль",StringComparison.Ordinal));
        Check(PdfReport.Render(report).AsSpan().StartsWith("%PDF-"u8));
        foreach(var s in report.Sketch!.Segments) s.EnsureValid();
        var dxf=Encoding.ASCII.GetString(SheetWorkspace.FlatDxf(result));
        Check(dxf.Contains("FLAT",StringComparison.Ordinal) && dxf.Contains("BEND",StringComparison.Ordinal) && dxf.Contains("AUX",StringComparison.Ordinal));
        var name=Path.Combine(temps.FullName,"control.sheet.bcproj");
        var json=new JsonSerializerOptions { RespectRequiredConstructorParameters=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow };
        var store=new ProjectStore();
        if(!File.Exists(name))
        {
            var snapshot=new SheetDocument(SheetWorkspace.FileFormat,SheetWorkspace.RecipeVersion,d,report);
            store.Create(name,Guid.NewGuid(),JsonSerializer.SerializeToElement(snapshot,json));
            var restored=SheetWorkspace.ReadDocument(store.Open(name).Data);
            Check(restored.Snapshot?.Status==report.Status);
            Check(restored.Draft.Legs.Count==d.Legs.Count);
            Near(expected,SheetStrip.Calculate(SheetWorkspace.Prepare(restored.Draft)).Value!.FlatLengthMm);
        }
    }
    var sample=SheetWorkspace.Example("Z");
    var input2=SheetWorkspace.Prepare(sample with { Width="", Density="7850",DensitySource="Демонстрационная запись" });
    var noWidth=SheetStrip.Calculate(input2);
    Check(noWidth.Value is { MassKg:null,AreaMm2:null });
    Throws<ArgumentException>(()=>SheetWorkspace.FlatDxf(noWidth.Value!));
    var changed=sample with { IsDemonstration=false,Density="7850",DensitySource="Документ образца" };
    var mass=SheetStrip.Calculate(SheetWorkspace.Prepare(changed)).Value!;
    Near(mass.AreaMm2!.Value*2*7850/1e9,mass.MassKg!.Value);
    sample.Folds[0].Quantity="BA"; sample.Folds[0].Value="0";
    var invalid=SheetWorkspace.Prepare(sample);
    var invalidReport=SheetWorkspace.Report(sample,invalid,SheetStrip.Calculate(invalid),date,"1.0.0");
    Check(invalidReport.Results.Count==0 && invalidReport.Sketch is null &&
        invalidReport.Status.StartsWith("Недействительный",StringComparison.Ordinal));
    var unusual = SheetWorkspace.Example("L");
    unusual.Folds[0].Value="0,364582";
    var unusualInput=SheetWorkspace.Prepare(unusual with { Density="-1",DensitySource="Неверный контроль" });
    var unusualValue=SheetStrip.Calculate(unusualInput);
    var unusualReport=SheetWorkspace.Report(unusual,unusualInput,unusualValue,date,"1.0.0");
    Check(unusualReport.Breakdown.Any(x=>x.Value.Contains("0,364582",StringComparison.Ordinal)));
    Check(unusualReport.Mass.Count==0 && unusualReport.Diagnostics.Any(x=>x.Name.StartsWith("BC-002",StringComparison.Ordinal)));
    var data=unusualInput.Folds[0].Rule!;
    var table=new SheetTableSelection("DemoCal","1",new(data.Profile with { Id="DemoCal" },data.Conditions,2,2,
        AngleConvention.TurnRadians,SheetTableQuantity.KFactor,[new(data.TurnRad,.4)]));
    unusual.Folds[0].SavedTable=table;
    var own=unusual with { IsDemonstration=false };
    var demoInput=SheetWorkspace.Prepare(own);
    var fromDemo=SheetStrip.Calculate(demoInput);
    Check(fromDemo.Value is not null && SheetWorkspace.Report(own,demoInput,fromDemo,date,"1.0.0").Status.StartsWith("Демонстрационный"));
    foreach(var noMass in new[]{own with { Density="7850",DensitySource="" },own with{Density="не число",DensitySource="Документ"} })
    {
        var parsed=SheetWorkspace.Prepare(noMass);
        var validLayout=SheetStrip.Calculate(parsed);
        Check(validLayout.Value is { MassKg:null,FlatLengthMm:>0 });
        var diagnostic=SheetWorkspace.Report(noMass,parsed,validLayout,date,"1.0.0");
        Check(diagnostic.Mass.Count==0 && diagnostic.Results.Any(r=>r.Name=="Длина развёртки"));
        Check(!HtmlReport.Render(diagnostic).Contains("NaN",StringComparison.Ordinal));
    }
    var good=SheetWorkspace.Report(own,demoInput,fromDemo,date,"1.0.0");
    var sketch=good.Sketch!;
    foreach(var malformed in new[] {
        good with { Inputs=[null!] }, good with { Sketch=sketch with { Segments=null! } },
        good with { Sketch=sketch with { Markers=[null!] } },
        good with { Sketch=sketch with { Markers=[new(1,1,null!)] } },
        good with { Sketch=sketch with { Segments=[null!] } }
    })
    {
        Throws<ArgumentException>(()=>HtmlReport.Render(malformed));
        Throws<ArgumentException>(()=>PdfReport.Render(malformed));
    }
    unusual.Folds[0].SavedTable=table with { Profile=table.Profile with { Reference=null! } };
    Throws<FormatException>(()=>SheetWorkspace.Prepare(own));
    var plain=SheetWorkspace.Example("L");
    var savedDocument=new SheetDocument(SheetWorkspace.FileFormat,SheetWorkspace.RecipeVersion,plain,null);
    JsonObject Serialized()=>JsonSerializer.SerializeToNode(savedDocument)!.AsObject();
    var withoutBasis=Serialized();
    withoutBasis["Draft"]!["Legs"]![0]!.AsObject().Remove("Basis");
    Throws<FormatException>(()=>SheetWorkspace.ReadDocument(JsonSerializer.SerializeToElement(withoutBasis)));
    var withoutQuantity=Serialized();
    withoutQuantity["Draft"]!["Folds"]![0]!.AsObject().Remove("Quantity");
    Throws<FormatException>(()=>SheetWorkspace.ReadDocument(JsonSerializer.SerializeToElement(withoutQuantity)));
    var withoutTableState=Serialized();
    withoutTableState["Draft"]!["Folds"]![0]!.AsObject().Remove("SavedTable");
    Throws<FormatException>(()=>SheetWorkspace.ReadDocument(JsonSerializer.SerializeToElement(withoutTableState)));
    var noRoundingInput=SheetWorkspace.Prepare(plain);
    var baseline=SheetStrip.Calculate(noRoundingInput);
    var flatBytes=SheetWorkspace.FlatDxf(baseline.Value!);
    OutputUnits.Choose(new(OutputLengthUnit.Inch,OutputAngleUnit.Radian,OutputMassUnit.Gram,2,OutputSeparator.Point));
    var inches=SheetWorkspace.Report(plain,noRoundingInput,baseline,date,"1.0.0");
    Check(inches.Results.Any(x=>x.Name.StartsWith("Округлённый вид",StringComparison.Ordinal)&&x.Value=="3.80 дюйм"));
    Check(inches.Results.Any(x=>x.Name=="Длина развёртки"&&x.Value.EndsWith(" мм",StringComparison.Ordinal)));
    Check(flatBytes.AsSpan().SequenceEqual(SheetWorkspace.FlatDxf(baseline.Value!)));
    OutputUnits.Choose(OutputFormat.Default);
    Console.WriteLine("PASS: 5 sheet profile presets, independent lengths, density and unavailable width, project round-trip, report PDF/HTML, layered flat DXF, invalid state.");
}
finally { temps.Delete(true); }
static void Near(double a,double b)=>Check(Math.Abs(a-b)<1e-8);
static void Check(bool test) { if(!test) throw new Exception("Sheet UI model assertion failed."); }
static void Throws<T>(Action a) where T:Exception
{
    try { a(); } catch(T) { return; }
    throw new Exception("Expected "+typeof(T).Name);
}
