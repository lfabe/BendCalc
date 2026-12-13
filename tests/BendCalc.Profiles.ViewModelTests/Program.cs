using BendCalc.Desktop.Profiles;
using BendCalc.Calculations;
using BendCalc.Infrastructure.Profiles;

var sample = new ProfileTrial("Контрольный", 90m, 2m, 96m, new(40m,60m,2m,true,.01m));
var reading = ProfileCalibration.Evaluate(sample);
var v = reading.Outcome.Value ?? throw new Exception(reading.Verdict);
Check(Math.Abs(v.EffectiveK-(4/Math.PI-1)) < 1e-14);
Check(v.BendAllowanceMm==4 && v.BendDeductionMm==4 && v.KUncertainty > 0);
Check(reading.Verdict.Contains("только по длине"));
Check(ProfileCalibration.Evaluate(sample with { TurnDegrees=-90m }).Outcome.Value?.EffectiveK==v.EffectiveK);
var extreme = ProfileCalibration.Evaluate(sample with { MeasuredLengthMm=99m });
Check(extreme.Outcome.Value is null && extreme.Verdict.Contains("BC-012") && extreme.Verdict.Contains("Наблюдаемое"));
Check(ProfileCalibration.Evaluate(sample with { Geometry=sample.Geometry! with { ExcludesAllowances=false } }).Outcome.Value is null);
Check(ProfileCalibration.Evaluate(sample with { Geometry=null }).Outcome.Value is null);
Check(ProfileCalibration.Parse(" +000,1200 ", "x")==.12m);
Check(ProfileCalibration.Parse("-0,00", "x")==0m);
Check(ProfileCalibration.Parse("-12.3000", "x")==-12.3m);
Check(ProfileCalibration.Optional(" ", "x") is null);
foreach(var bad in new[]{"1,234.5","0.12345678901234567890123456789","0.00000000000000000000000000001","1 234","0x10","1e2","()"})
{
    try { _=ProfileCalibration.Parse(bad,"x"); }
    catch(FormatException) { continue; }
    throw new Exception($"Accepted unrepresentable or malformed input {bad}");
}
var requested=new BendConditions("С235","N","Полоса 2 мм","поперёк","Станок","V16","Воздушная");
var draft=new ProfileDraft("Контроль №1",CalculationMethods.SheetInverse.Id,CalculationMethods.SheetInverse.Version,
    new(requested.Material,requested.MaterialState,requested.Section,requested.Machine,requested.Tool,requested.Process,requested.Orientation),
    "Протокол",new(2026,12,13),ProfileEvidence.User,"",new Dictionary<string,decimal>(),
    [sample, sample with { Id="Повторный",MeasuredLengthMm=96.2m }, sample with { Id="Обратный",TurnDegrees=-90m },
     sample with { Id="Иной радиус",Geometry=sample.Geometry! with { InsideRadiusMm=2.5m } }],new(90m,90m,2m,2m),"Технолог");
var folder=Directory.CreateTempSubdirectory("bendcalc-profile-control-");
try
{
    var repository=new ProfileArchive(folder.FullName);
    var profile=repository.Create(Guid.NewGuid(),draft);
    var fromArchive=repository.Open(profile.Id,profile.Version);
    SheetTableSelection Build(ProfileRevision p,BendConditions c,decimal t=2m)=>
        ProfileCalibration.BuildTable(repository,p.Id,p.Version,p.Fingerprint,c,t,2m,1,SheetTableQuantity.BendAllowance);
    var table=Build(fromArchive,requested);
    Check(table.Profile.Points.Length==1);
    Check(Math.Abs(table.Profile.Points[0].Value-4.1)<1e-12);
    Check(table.Profile.Reference.Version=="1");
    Check(table.Profile.Reference.Status==ProfileStatus.User);
    Check(table.Profile.Reference.Source.Contains(fromArchive.Fingerprint,StringComparison.Ordinal));
    Check(table.Profile.Interpolation==InterpolationRule.ExactOnly);
    Throws<ArgumentException>(()=>Build(profile,requested with { Tool="V20" }));
    Throws<ArgumentException>(()=>Build(profile,requested,3m));
    Throws<BendCalc.Infrastructure.Projects.ProjectConflictException>(()=>Build(profile with { Fingerprint=new string('0',64) },requested));
    var forged=Build(profile with { Draft=draft with {
        Evidence=ProfileEvidence.EnterpriseApproved,Trials=[sample with { MeasuredLengthMm=98m }] } },requested);
    Check(forged.Profile.Reference.Status==ProfileStatus.User && forged.Profile.Points[0]==table.Profile.Points[0]);
    Throws<ArgumentException>(()=>Build(repository.Create(Guid.NewGuid(),draft with {
        Interpolation=ProfileInterpolation.LinearBetweenRecordedNodes }),requested));
    Throws<ArgumentException>(()=>Build(repository.Create(Guid.NewGuid(),draft with {
        Trials=[sample,sample with { Id="Вне модели",MeasuredLengthMm=99m }] }),requested));
    Throws<ArgumentException>(()=>Build(repository.Create(Guid.NewGuid(),draft with {
        Trials=[sample,sample with { Id="Другие полки",Geometry=sample.Geometry! with { OutsideAMm=50m,OutsideBMm=50m } }] }),requested));
    var approved=repository.Create(Guid.NewGuid(),draft with { Evidence=ProfileEvidence.EnterpriseApproved,
        ApprovalReference="Проверочный протокол" });
    Check(Build(approved,requested).Profile.Reference.Status==ProfileStatus.User);
}
finally { folder.Delete(recursive:true); }
Console.WriteLine("PASS: calibration view model, explicit raw measurements, format and precision, threshold diagnostics.");
static void Check(bool b) { if(!b) throw new Exception("Profile calculation gate failed."); }

static void Throws<T>(Action action) where T:Exception
{
    try { action(); }
    catch(T) { return; }
    throw new Exception("Expected " + typeof(T).Name);
}
