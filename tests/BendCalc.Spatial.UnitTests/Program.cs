using BendCalc.Spatial;

var path = new SpatialTubeInput(new(0,0,0),new(1,0,0),new(0,0,1),new RoundTubeEnvelope(6,1),
    [new TubeStraight("a",20),new TubeBend("b",10,Math.PI/2,0),new TubeStraight("c",5),
    new TubeBend("d",10,Math.PI/2,Math.PI/2),new TubeStraight("e",10)]);
var result = SpatialTube.Build(path);
Ok(result.IsValid, "spatial round tube");
Num(35+10*Math.PI,result.TotalLengthMm!.Value);
Vec(new(30,25,20),result.Segments[^1].End);
Vec(new(0,0,1),result.Segments[^1].EndTangent);
Vec(new(1,0,0),result.Segments[3].PlaneNormal);
Vec(new(30,15,10),result.Segments[3].Center!.Value);
var translated = SpatialTube.Build(path with { Origin = new(40,-2,12) });
Vec(new(70,23,32),translated.Segments[^1].End);
Num(result.TotalLengthMm!.Value,translated.TotalLengthMm!.Value);
var reverse = SpatialTube.Build(path with { Elements = [new TubeBend("R",10,-Math.PI/2,0)] });
Vec(new(10,-10,0),reverse.Segments.Single().End);
Ok(!SpatialTube.Build(path with { InitialPlaneNormal = new(1,0,0) }).IsValid, "collinear frame");
Ok(!SpatialTube.Build(path with { Section = new RoundTubeEnvelope(6,3) }).IsValid, "tube bore");
Ok(!SpatialTube.Build(path with { Elements = [new TubeBend("x",3,Math.PI/2,0)] }).IsValid, "inner radius invalid");
Ok(!SpatialTube.Build(path with { Elements = [new TubeStraight("x",1e-300),new TubeStraight("y",1e12)] }).IsValid, "range");
var profile = SpatialTube.Build(path with { Section = new ProfileTubeEnvelope(6,4,"P.06"), Elements = [new TubeBend("x",10,Math.PI/2,0)] });
Ok(profile.IsValid, "profile envelope");
var overlap = SpatialTube.Build(path with { Section = new RoundTubeEnvelope(6,1), Elements = [
    new TubeStraight("s1",30), new TubeBend("bend1",3.1,Math.PI,0), new TubeStraight("s2",30),
    new TubeBend("bend2",3.1,Math.PI,0), new TubeStraight("s3",30)
]});
Ok(overlap.IsValid && overlap.Clearance != SpatialClearance.ProvenClear,
    "returning to existing line cannot certify material clearance");
var adjacentFold = SpatialTube.Build(path with { Elements =
    [new TubeBend("1",10,Math.PI,0),new TubeBend("2",11,Math.PI,0)] });
Ok(adjacentFold.Clearance == SpatialClearance.Indeterminate, "coincident-plane free ends of neighboring arcs are not certified");
var shallow = path with { Section = new RoundTubeEnvelope(11.99999986,1), Elements = [
    new TubeStraight("s1",100),new TubeBend("a1",19.99999995,Math.PI,0),new TubeStraight("s2",100),
    new TubeBend("a2",14.00000005,Math.PI,0),new TubeStraight("s3",50)
]};
Ok(SpatialTube.Build(shallow).Clearance==SpatialClearance.Indeterminate, "narrow overlap envelope");
Ok(SpatialTube.Build(shallow with { Origin=new(0,900000000,0) }).Clearance==SpatialClearance.Indeterminate,
   "narrow gap must not change by translation");
Console.WriteLine("PASS: spatial frame, analytic turns, translated invariance, invalid input and conservative material-check status.");
static void Vec(Point3 expected,Point3 actual) { Num(expected.X,actual.X); Num(expected.Y,actual.Y); Num(expected.Z,actual.Z); }
static void Num(double expected,double actual) { if(!double.IsFinite(actual)||Math.Abs(expected-actual)>1e-9) throw new Exception($"{expected} != {actual}"); }
static void Ok(bool pass,string why) { if(!pass) throw new Exception(why); }
