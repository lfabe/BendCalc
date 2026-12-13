using BendCalc.Technology;

var reference = new AirBendInput(SheetFamily.MildSteel, BendProcess.AirV, 90m, 2m, 16m, 1250m, 420m, 15m, FlangeBasis.OutsideVirtualApex);
var calculated = TechnologyEstimates.AirBend(reference);
Require(calculated.IsAvailable);
Equal(186.375m,calculated.Values!.ForceKn);
Equal(12.32m,calculated.Values.MinimumFlangeMm);
Equal(2.56m,calculated.Values.ExpectedInnerRadiusMm);
Equal(16m,calculated.Values.NominalOpeningMm);
Require(!TechnologyEstimates.AirBend(reference with { OpeningMm=9.99m }).IsAvailable);
Require(!TechnologyEstimates.AirBend(reference with { Process=BendProcess.Coining }).IsAvailable);
Require(!TechnologyEstimates.AirBend(reference with { Family=SheetFamily.Other }).IsAvailable);
Require(!TechnologyEstimates.AirBend(reference with { TurnDegrees=75m }).IsAvailable);
Require(!calculated.Diagnostics.Any(d=>d.Code=="BC-012"));
Require(TechnologyEstimates.AirBend(reference with { AvailableFlangeMm=1m }).Diagnostics.Any(d=>d.Code=="BC-012"&&d.Message.Contains("короче")));
Require(TechnologyEstimates.AirBend(reference with { AvailableFlangeMm=12.32m }).Diagnostics.All(d=>d.Code!="BC-012"));
foreach(var basis in new[]{FlangeBasis.Tangency, FlangeBasis.Unspecified, (FlangeBasis)123})
    Require(TechnologyEstimates.AirBend(reference with { AvailableFlangeMm=10m,AvailableFlangeBasis=basis }).Diagnostics
        .Any(d=>d.Code=="BC-012"&&d.Message.Contains("не сравнивалась")));
Require(TechnologyEstimates.AirBend(reference with { ThicknessMm=.001m,OpeningMm=1_000_000m,
    BendLengthMm=.001m,TensileStrengthMpa=.001m,AvailableFlangeMm=null }).Values!.ForceKn>0m);
var context = new RadiusScope("Test steel", "N", "перпендикулярно", "V16", BendProcess.AirV,90m);
var profile = new RadiusRule("test", "1", context, 1.5m, 2.5m,1.2m,0.9m,6m,"данные испытания");
var limits = TechnologyEstimates.RadiusLimits(new(context,2m,[profile]));
Require(limits.IsAvailable);
Equal(2.4m,limits.Values!.MinimumFinishedRadiusMm);
Equal(1.8m,limits.Values.MinimumToolRadiusMm);
Equal(12m,limits.Values.MinimumOpeningMm);
Require(!TechnologyEstimates.RadiusLimits(new(context,3m,[profile])).IsAvailable);
Require(!TechnologyEstimates.RadiusLimits(new(context,2m,[profile,profile with { Id="alt" }])).IsAvailable);
Require(!TechnologyEstimates.RadiusLimits(new(context with { Tool="other" },2m,[profile])).IsAvailable);
var edge=TechnologyEstimates.OutsideHoleEdge(new(10.5m,5m,2m,90m,HoleGuideline.ProtolabsOutside90));
Require(edge.IsAvailable && edge.Values!.MeetsGuideline);
Equal(8m,edge.Values!.NearestEdgeDistanceMm);
Require(!TechnologyEstimates.OutsideHoleEdge(new(10.49m,5m,2m,90m,HoleGuideline.ProtolabsOutside90)).Values!.MeetsGuideline);
Require(!TechnologyEstimates.OutsideHoleEdge(new(10.5m,5m,2m,60m,HoleGuideline.ProtolabsOutside90)).IsAvailable);
Equal(5m,TechnologyEstimates.FlatHoleGap(new(10m,6m,4m)).Values!.SignedGapMm);
Equal(-2m,TechnologyEstimates.FlatHoleGap(new(3m,6m,4m)).Values!.SignedGapMm);
Require(!TechnologyEstimates.AirBend(reference with { OpeningMm=8e-28m, ThicknessMm=1e-28m }).IsAvailable);
Require(!TechnologyEstimates.OutsideHoleEdge(new(10.5m,5.0000000000000000000000000001m,2m,90m,HoleGuideline.ProtolabsOutside90)).IsAvailable);
Require(!TechnologyEstimates.OutsideHoleEdge(new(10.5m,5.000001m,2m,90m,HoleGuideline.ProtolabsOutside90)).Values!.MeetsGuideline);
Require(TechnologyEstimates.FlatHoleGap(new(1.5m,2m,1m)).Values is { SignedGapMm:0m,OverlapsZone:false });
Require(TechnologyEstimates.FlatHoleGap(new(1.5m,2.000001m,1m)).Values is { SignedGapMm:-.0000005m,OverlapsZone:true });
Require(!TechnologyEstimates.RadiusLimits(new(context,2m,[profile with { ToolRadiusFactor=1e-28m }])).IsAvailable);
Console.WriteLine("PASS: force, limits under explicit source, rejected domains, outside edge and independent flat bend gap.");
static void Equal(decimal a,decimal b) { if(a!=b) throw new Exception($"{a} != {b}"); }
static void Require(bool value) { if(!value) throw new Exception("Expected an explicit estimate or explicit rejection."); }
