using BendCalc.Application;
using static BendCalc.Application.UnitDimension;

var engine = new ExpressionEngine();
ExpressionField L(string name, string expression) => new(name, expression, Length);
ExpressionField A(string name, string expression) => new(name, expression, Angle);
ExpressionField S(string name, string expression) => new(name, expression, Scalar);
var common = new[] { L("H", "20 mm"), A("turn", "90 deg"), L("side", "H - 2 mm") };
var fields = engine.Evaluate(common, [L("H", "2.5 cm"), L("A1", "side*2 + 1,5 mm"), S("ratio", "(4 mm) / (2 mm)"), A("angle2", "turn/2")]);
Ok(fields.Success, "all good");
Equal(23, fields.Values["side"].Magnitude);
Equal(47.5, fields.Values["A1"].Magnitude);
Equal(2, fields.Values["ratio"].Magnitude);
Equal(Math.PI / 4, fields.Values["angle2"].Magnitude);
Equal(18, engine.Evaluate(common, []).Values["side"].Magnitude);
var bad = engine.Evaluate(common, [L("H", "unknown"), L("depth", "turn + 1 mm"), L("mix", "side"), S("z", "1/0"), L("length", "2 mm")]);
foreach (var key in new[] { "H", "depth", "mix", "z" })
    Ok(bad.Diagnostics.Any(d => d.Field == key && d.Code == "BC-009") && !bad.Values.ContainsKey(key), key);
Equal(2, bad.Values["length"].Magnitude);
var cycle = engine.Evaluate([], [L("a", "b"), L("b", "c"), L("c", "a"), L("d", "b"), L("ok", "12 mm")]);
Ok(cycle.Diagnostics.Count == 4 && cycle.Values.Count == 1, "isolated cycle");
foreach (var rejected in new[] { "1,2.3", "4 mm mm", "f(2)", "2 ^ 3", "0x2", "2/**/3", new string('(', 100) + "2" + new string(')', 100), "1e309", "9e200*9e200" })
    Ok(!engine.Evaluate([], [S("input", rejected)]).Success, rejected);
Ok(!engine.Evaluate([], [L("copy", "H"), L("H", "1 mm"), L("H", "2 mm")]).Values.ContainsKey("copy"), "ambiguous columns do not resolve");
Ok(!engine.Evaluate([S("p", "1")],[L("p","2 mm")]).Values.ContainsKey("p"), "override cannot change dimension");
Ok(!engine.Evaluate([L("H", "20 mm")],[L("copy", "h")]).Values.ContainsKey("copy"), "explicit name case");
var ascending = Enumerable.Range(0, 40).Select(i => S($"ascending_{i:00}", i == 0 ? "1" : $"ascending_{i-1:00}+1")).ToArray();
var a = engine.Evaluate([], ascending);
Ok(a.Values.ContainsKey("ascending_31") && !a.Values.ContainsKey("ascending_32"), "cached dependencies cannot bypass depth");
var descending = Enumerable.Range(0, 40).Select(i => S($"descending_{i:00}", i == 39 ? "1" : $"descending_{i+1:00}+1")).ToArray();
var desc = engine.Evaluate([], descending);
Ok(desc.Values.ContainsKey("descending_08") && !desc.Values.ContainsKey("descending_07"), "long root cannot poison independently shorter dependencies");
foreach (var underflow in new[] {
    "1e-200 mm * 1e-200 * 1e200 * 1e200 + 1 mm", "1e-400 mm * 1e300 * 1e100 + 1 mm",
    "1e-200 / 1e200 * 1e200 * 1e200 mm + 1 mm", "1e-320 m * 1e300 * 1e17"
})
    Ok(!engine.Evaluate([], [L("H", underflow)]).Success, underflow);
Ok(!engine.Evaluate([], [A("theta","1e-307°")]).Success, "unit conversion creates subnormal");
Equal(0, engine.Evaluate([], [L("zero", "0e-400 mm * 1e10")]).Values["zero"].Magnitude);
foreach (var badScale in new[] { "1, mm", "(1e308 mm + 1 mm) - 1e308 mm + 1 mm",
    "9007199254740993 mm - 9007199254740992 mm + 1 mm", "1e12 mm + 1e-7 mm",
    "1e12 mm - 0.00004 mm" })
    Ok(!engine.Evaluate([], [L("length", badScale)]).Success, badScale);
Equal(1e12, engine.Evaluate([], [L("large", "1e12 mm + 0 mm")]).Values["large"].Magnitude);
Equal(1, engine.Evaluate([], [L("exact", "(1e12 mm - 0.0001 mm - 1e12 mm) * 10000 + 2 mm")]).Values["exact"].Magnitude);
Equal(1, engine.Evaluate([], [L("exact", "(1e12 mm - 999999999999.9999 mm) * 10000")]).Values["exact"].Magnitude);
Exception? deepFailure = null;
var deepThread = new Thread(() =>
{
    try
    {
        foreach (var ascendingNames in new[] { true, false })
        {
            string Name(int i) => $"a{(ascendingNames ? i : 31-i):00}";
            var paras = Enumerable.Range(0, 32).Select(i =>
                S(Name(i), new string('(', 25) + (i == 31 ? "1" : Name(i + 1)) + new string(')', 25))).ToArray();
            var check = engine.Evaluate([], paras);
            Ok(!check.Values.ContainsKey(Name(0)) && check.Values.ContainsKey(Name(30)),
                "combined dependency and parenthesis budget, regardless of caching order");
        }
    }
    catch (Exception ex) { deepFailure = ex; }
}, 1024*1024);
deepThread.Start();
deepThread.Join();
if (deepFailure is not null) throw deepFailure;
Console.WriteLine("PASS: unit conversion, row override, decimal syntax, cycles, unknown fields, error isolation and bounded grammar.");
static void Equal(double a, double b) { if (!double.IsFinite(b) || Math.Abs(a-b)>1e-12) throw new Exception($"{a} != {b}"); }
static void Ok(bool passed, string feature) { if (!passed) throw new Exception(feature); }
