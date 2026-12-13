using System.Collections.Immutable;
using BendCalc.Calculations;

namespace BendCalc.Calculations.UnitTests;

internal static partial class Program
{
    private static void BlankTests()
    {
        var rho = new DensityRecord("MAT-QA", "Образец", "Тест", 7800, "TEST_STRATEGY ADD", "1",
            "Синтетические данные", MaterialDataKind.Demonstration);
        var first = new BlankAllowance("end1", "Левый торец", 1.5, "Карта 1", "Обрезка");
        var last = new BlankAllowance("end2", "Правый торец", 1.5, "Карта 1", "Обрезка");
        var bracket = new BlankInput(198.84955592153875, MassSection.Round(6), [first, last], rho);
        var correction = new BlankCorrection(-.5, "Испытание 1", "Гибка", Demo);
        var perMetre = new LinearWeightRecord("MAT-QA", "Образец", "Тест", bracket.Section,
            .22053980428200347, "Карта QA", "1", "Синтетические данные", MaterialDataKind.Demonstration);

        static void Has(BlankResult r, string code, DiagnosticSeverity level = DiagnosticSeverity.Error) =>
            Require(r.Diagnostics.Any(d => d.Code == code && d.Severity == level && d.Parameter.Length > 0 &&
                d.Reason.Length > 0 && d.Correction.Length > 0), $"missing {code} ({level})");

        static void NoBlank(BlankResult r, string code)
        {
            Require(r.Status == CalculationStatus.Invalid && r.BlankLengthMm is null && r.BlankMassKg is null,
                "invalid input produced a usable blank");
            Has(r, code);
        }

        Case("04-01/02 ADD independent allowances and absent correction", () =>
        {
            var r = BlankCalculator.Calculate(bracket);
            Require(r.Status == CalculationStatus.Geometric && r.TechnicalCorrectionMm is null &&
                r.CorrectionState == BlankCorrectionState.NotSpecified, "absent correction was confirmed");
            Near(198.849555921539, r.GeometricLengthMm!.Value);
            Near(198.849555921539, r.IncludedLengthMm!.Value);
            Near(3, r.AllowanceTotalMm!.Value);
            Near(201.849555921539, r.BlankLengthMm!.Value);
            Require(r.Allowances.SequenceEqual(new[] { first, last }) && first.Unit == "мм",
                "allowance basis/operation/order lost");
            Has(r, "BC-011", DiagnosticSeverity.Warning);
        });

        Case("04-02 named correction differs from absence, including explicit zero", () =>
        {
            foreach (var delta in new[] { -.5, 0, .5 })
            {
                var r = BlankCalculator.Calculate(bracket with { Correction = correction with { LengthMm = delta } });
                Require(r.Status == CalculationStatus.Profiled && r.CorrectionState == BlankCorrectionState.Additive &&
                    r.Correction?.Profile == Demo && !r.Diagnostics.Any(d => d.Code == "BC-011"), "missing correction source");
                Near(delta, r.TechnicalCorrectionMm!.Value);
                Near(201.849555921539 + delta, r.BlankLengthMm!.Value);
                Near(198.849555921539, r.GeometricLengthMm!.Value);
            }
        });

        Case("04-03 reject duplicate effects and nonpositive blank without losing original axis", () =>
        {
            var already = BlankCalculator.Calculate(bracket with { CorrectionAlreadyIncluded = true });
            Require(already.CorrectionState == BlankCorrectionState.IncludedInMethod &&
                already.TechnicalCorrectionMm is null && !already.Diagnostics.Any(d => d.Code == "BC-011"),
                "included correction was added or not identified");
            Near(201.849555921539, already.BlankLengthMm!.Value);
            NoBlank(BlankCalculator.Calculate(bracket with { CorrectionAlreadyIncluded = true, Correction = correction }), "BC-012");
            NoBlank(BlankCalculator.Calculate(bracket with { Correction = correction with { EffectId = "end1" } }), "BC-012");
            NoBlank(BlankCalculator.Calculate(bracket with { Allowances = [first, first] }), "BC-012");
            foreach (var delta in new[] { -100, -101 })
            {
                var r = BlankCalculator.Calculate(bracket with { GeometricLengthMm = 100, Allowances = [], Correction = correction with { LengthMm = delta } });
                NoBlank(r, "BC-002");
                Near(100, r.GeometricLengthMm!.Value);
                Near(.022053980428200347, r.ProductMassKg!.Value);
            }
        });

        Case("04-01 signed nonzero allowances require individual purpose, ID, operation and basis", () =>
        {
            var r = BlankCalculator.Calculate(bracket with { Allowances = [first, last with { LengthMm = -2 }] });
            Near(-.5, r.AllowanceTotalMm!.Value);
            Near(198.349555921539, r.BlankLengthMm!.Value);
            foreach (var row in new[] { first with { Id = "" }, first with { Purpose = "" },
                first with { Operation = " " }, first with { Basis = " " } })
                NoBlank(BlankCalculator.Calculate(bracket with { Allowances = [row] }), "BC-001");
            NoBlank(BlankCalculator.Calculate(bracket with { Allowances = [first with { LengthMm = 0 }] }), "BC-002");
            NoBlank(BlankCalculator.Calculate(bracket with { Correction = correction with { Basis = "" } }), "BC-001");
            NoBlank(BlankCalculator.Calculate(bracket with { Correction = correction with { Profile = Demo with { Version = "" } } }), "BC-012");
        });

        Case("04-04/05 ADD theoretical product mass and distinct blank mass", () =>
        {
            var r = BlankCalculator.Calculate(bracket);
            Near(28.274333882308138, r.SectionAreaMm2!.Value);
            Near(.043854242144499465, r.ProductMassKg!.Value);
            Near(.044515861557345476, r.BlankMassKg!.Value);
            Require(r.MassBasis == MassBasis.DensityAndArea && r.Density == rho, "missing density basis");
            var version = rho with { DensityKgPerM3 = 3900, Version = "2" };
            var updated = BlankCalculator.Calculate(bracket with { Density = version });
            Near(.021927121072249732, updated.ProductMassKg!.Value);
            Near(.022257930778672738, updated.BlankMassKg!.Value);
            Require(r.Density == rho && updated.Density == version, "old material snapshot was changed");
        });

        Case("04-04 equivalent documented linear mass, geometric mass and absent density", () =>
        {
            var linear = BlankCalculator.Calculate(bracket with { Density = null, LinearWeight = perMetre });
            Near(.043854242144499465, linear.ProductMassKg!.Value);
            Near(.044515861557345476, linear.BlankMassKg!.Value);
            Require(linear.MassBasis == MassBasis.LinearWeight && linear.LinearWeight == perMetre, "linear mass ignored");
            var missing = BlankCalculator.Calculate(bracket with { Density = null });
            Has(missing, "BC-010", DiagnosticSeverity.Warning);
            Require(missing.ProductMassKg is null && missing.BlankMassKg is null &&
                missing.MassBasis == MassBasis.Unavailable && missing.Status == CalculationStatus.Geometric,
                "missing mass is not zero and must not discard length");
            Near(201.849555921539, missing.BlankLengthMm!.Value);
            var mixed = BlankCalculator.Calculate(bracket with { LinearWeight = perMetre });
            Has(mixed, "BC-012");
            Require(mixed.ProductMassKg is null && mixed.BlankMassKg is null, "silently chose a mass source");
        });

        Case("04-05 partial selection is never a full product or cuttable blank", () =>
        {
            var r = BlankCalculator.Calculate(bracket with { PartialLengthMm = 100, Correction = correction });
            Require(r.Status == CalculationStatus.Partial && r.BlankLengthMm is null &&
                r.BlankMassKg is null && r.ProductMassKg is null, "partial result presented as complete");
            Near(198.849555921539, r.GeometricLengthMm!.Value);
            Near(100, r.IncludedLengthMm!.Value);
            NoBlank(BlankCalculator.Calculate(bracket with { PartialLengthMm = 199 }), "BC-002");
            NoBlank(BlankCalculator.Calculate(bracket with { PartialLengthMm = -1 }), "BC-002");
        });

        Case("08-01 explicit areas circle, square, rectangle, across-flats hexagon and tube", () =>
        {
            foreach (var (section, area) in new[]
            {
                (MassSection.Round(6), 28.274333882308138), (MassSection.Square(7), 49),
                (MassSection.Rectangle(7, 7), 49), (MassSection.Rectangle(20, 10), 200),
                (MassSection.Rectangle(10, 20), 200), (MassSection.Hexagon(10), 86.60254037844386),
                (MassSection.Tube(12, 1.5), 49.480084294039244)
            })
                Near(area, BlankCalculator.Calculate(bracket with { Section = section }).SectionAreaMm2!.Value);
            foreach (var invalid in new[] { MassSection.Round(0), MassSection.Rectangle(-1, 2), MassSection.Square(0),
                MassSection.Hexagon(-10), MassSection.Tube(12, 0), MassSection.Tube(12, 6), MassSection.Tube(12, 7) })
                NoBlank(BlankCalculator.Calculate(bracket with { Section = invalid }), "BC-002");
        });

        Case("11-01 rounded profile never inferred from bounding rectangle", () =>
        {
            var profile = MassSection.Profile("P 20×10");
            var noArea = BlankCalculator.Calculate(bracket with { Section = profile });
            Require(noArea.SectionAreaMm2 is null && noArea.ProductMassKg is null && noArea.BlankLengthMm > 0,
                "fabricated area or mass");
            var documented = BlankCalculator.Calculate(bracket with { GeometricLengthMm = 500, Section = profile, Density = null,
                LinearWeight = perMetre with { Section = profile, LinearWeightKgPerM = 1.2 }, Allowances = [] });
            Near(.6, documented.ProductMassKg!.Value);
            Near(.6, documented.BlankMassKg!.Value);
            Require(documented.SectionAreaMm2 is null, "linear weight does not establish geometric area");
            var actual = BlankCalculator.Calculate(bracket with { GeometricLengthMm = 500,
                Section = MassSection.Profile("P 20×10", 41, "Паспорт QA", "1") });
            Near(41, actual.SectionAreaMm2!.Value);
            Near(.1599, actual.ProductMassKg!.Value);
            var unsupported = BlankCalculator.Calculate(bracket with { Section = MassSection.Profile("P", 41) });
            Has(unsupported, "BC-012");
            Require(unsupported.BlankLengthMm.HasValue && unsupported.SectionAreaMm2 is null &&
                unsupported.ProductMassKg is null, "unsupported area should invalidate mass, not length");
        });

        Case("07-01/02 isolated published densities, explicit kind, version, property and scope", () =>
        {
            var catalog = DensityCatalog.All;
            Require(catalog.Length == 4 && catalog.Select(d => d.Id).Distinct().Count() == 4, "unexpected density records");
            foreach (var (term, density, host) in new[]
            {
                ("MBQ", 7850, "arcelormittal.com"), ("6063", 2700, "hydro.com"),
                ("304", 7900, "aperam.com"), ("Cu-ETP", 8940, "aurubis.com")
            })
            {
                var d = catalog.Single(x => x.Designation.Contains(term, StringComparison.Ordinal));
                Near(density, d.DensityKgPerM3, 0);
                Require(d.Kind == MaterialDataKind.Published && d.Source.Contains(host) && d.Unit == "кг/м³" &&
                    d.Version.Length > 0 && d.State.Length > 0 && d.Comment.Length > 0, "missing material provenance");
            }
        });

        Case("07-03 mismatched material, condition, section or missing evidence excludes only mass", () =>
        {
            foreach (var input in new[]
            {
                bracket with { MaterialId = "other" }, bracket with { MaterialState = "other" },
                bracket with { Density = rho with { Source = "" } },
                bracket with { Density = rho with { Version = "" } },
                bracket with { Density = rho with { Kind = (MaterialDataKind)100 } },
                bracket with { Density = null, LinearWeight = perMetre with { Section = MassSection.Round(7) } },
                bracket with { Density = null, LinearWeight = perMetre with { Source = " " } },
                bracket with { Density = null, LinearWeight = perMetre, MaterialId = "other" },
                bracket with { Density = null, LinearWeight = perMetre, MaterialState = "other" }
            })
            {
                var r = BlankCalculator.Calculate(input);
                Has(r, "BC-012");
                Require(r.ProductMassKg is null && r.BlankMassKg is null, "adopted inapplicable mass data");
                Near(201.849555921539, r.BlankLengthMm!.Value);
            }
        });

        Case("NF-05 blank rejects non-finite inputs, invalid sections and mass arithmetic", () =>
        {
            NoBlank(BlankCalculator.Calculate(null), "BC-001");
            foreach (var v in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 0d, -1d })
            {
                NoBlank(BlankCalculator.Calculate(bracket with { GeometricLengthMm = v }), "BC-002");
                NoBlank(BlankCalculator.Calculate(bracket with { Section = MassSection.Round(v) }), "BC-002");
                var r = BlankCalculator.Calculate(bracket with { Density = rho with { DensityKgPerM3 = v } });
                Require(r.ProductMassKg is null && r.BlankMassKg is null && r.BlankLengthMm > 0, "invalid density used");
                Has(r, "BC-002");
                if (!double.IsFinite(v))
                {
                    NoBlank(BlankCalculator.Calculate(bracket with { Correction = correction with { LengthMm = v } }), "BC-002");
                    NoBlank(BlankCalculator.Calculate(bracket with { Allowances = [first with { LengthMm = v }] }), "BC-002");
                }
            }
            var overflow = BlankCalculator.Calculate(bracket with { Density = rho with { DensityKgPerM3 = double.MaxValue },
                GeometricLengthMm = 1e20 });
            Has(overflow, "BC-013");
            Require(overflow.BlankMassKg is null && overflow.ProductMassKg is null && overflow.BlankLengthMm > 0,
                "mass overflow must not drop length");
        });

        Case("07-04 changing a published record requires a separate user record", () =>
        {
            var seed = DensityCatalog.All.Single(d => d.Designation == "MBQ");
            var edited = seed with { DensityKgPerM3 = 3900, Version = "2" };
            var original = BlankCalculator.Calculate(bracket with { Density = seed, Section = MassSection.Round(20) });
            Require(original.BlankMassKg > 0, "valid MBQ record unavailable");
            var misleading = BlankCalculator.Calculate(bracket with { Density = edited, Section = MassSection.Round(20) });
            Has(misleading, "BC-012");
            Require(misleading.BlankMassKg is null && misleading.BlankLengthMm > 0, "altered published values were used");
            var user = edited with { Id = "MAT-U", Kind = MaterialDataKind.User, Source = "Измерение" };
            var updated = BlankCalculator.Calculate(bracket with { Density = user, MaterialId = user.Id, MaterialState = user.State });
            Near(.021927121072249732, updated.ProductMassKg!.Value);
            Require(original.Density == seed && original.Density.DensityKgPerM3 == 7850 &&
                DensityCatalog.All.Contains(seed), "stored density silently changed");
        });

        Case("NF-05 valid linear mass and length do not depend on representability of area", () =>
        {
            var section = MassSection.Square(1e180);
            var measured = BlankCalculator.Calculate(bracket with { Section = section,
                LinearWeight = perMetre with { Section = section }, Density = null });
            Has(measured, "BC-013");
            Require(measured.SectionAreaMm2 is null && measured.Status == CalculationStatus.Geometric,
                "area overflow should affect only calculations that require area");
            Near(201.849555921539, measured.BlankLengthMm!.Value);
            Near(.044515861557345476, measured.BlankMassKg!.Value);
        });

        Case("NF-05 safe product scaling and separate product/blank failures", () =>
        {
            var wide = BlankCalculator.Calculate(bracket with { GeometricLengthMm = 1e-100, Allowances = [],
                Section = MassSection.Square(1e100), Density = rho with { DensityKgPerM3 = 1e150 } });
            Near(1, wide.ProductMassKg!.Value / 1e241);
            var asymmetric = BlankCalculator.Calculate(bracket with { GeometricLengthMm = 1,
                Allowances = [first with { LengthMm = 1e50 }], Density = null,
                LinearWeight = perMetre with { LinearWeightKgPerM = 1e300 } });
            Has(asymmetric, "BC-013");
            Near(1, asymmetric.ProductMassKg!.Value / 1e297);
            Require(asymmetric.BlankMassKg is null && asymmetric.BlankLengthMm > 0, "mass failure leaked to length");
        });

        Case("NF-06 operation count and incompatible or missing dimension fields", () =>
        {
            var many = Enumerable.Range(1, BlankCalculator.MaximumAllowances + 1)
                .Select(i => first with { Id = $"row-{i}" }).ToImmutableArray();
            NoBlank(BlankCalculator.Calculate(bracket with { Allowances = many }), "BC-012");
            NoBlank(BlankCalculator.Calculate(bracket with { Allowances = default }), "BC-001");
            NoBlank(BlankCalculator.Calculate(bracket with { Section = new(MassSectionKind.RoundTube, 12) }), "BC-001");
            NoBlank(BlankCalculator.Calculate(bracket with { Section = new(MassSectionKind.Square, 2, 3) }), "BC-004");
            NoBlank(BlankCalculator.Calculate(bracket with { Section = new((MassSectionKind)101) }), "BC-004");
        });

        Case("04-03 exact signed sum rejects nonpositive residuals in every cyclic order", () =>
        {
            foreach (var term in new[] { -1.5d, -1d, -double.BitIncrement(1), -double.BitDecrement(1), -.5 })
            {
                double[] terms = [1e35, 1e17, term, -100, -1e17, 1, -1e35];
                for (var i = 0; i < terms.Length; ++i)
                foreach (var sign in new[] { -1, 1 })
                {
                    var rows = Enumerable.Range(0, terms.Length).Select(j =>
                        first with { Id = $"r{j}", LengthMm = terms[(i + sign*j + terms.Length) % terms.Length] });
                    var result = BlankCalculator.Calculate(bracket with { GeometricLengthMm = 100, Allowances = [.. rows] });
                    if (term <= -1)
                        NoBlank(result, "BC-002");
                    else
                        Near(1 + term, result.BlankLengthMm!.Value, 0);
                }
            }
        });

        Case("NF-04 no intermediate overflow, round positive total to nearest even once", () =>
        {
            var x = double.MaxValue;
            var a = first with { Id = "A", LengthMm = x };
            var b = last with { Id = "B", LengthMm = x };
            var c = first with { Id = "C", LengthMm = -x };
            var d = last with { Id = "D", LengthMm = -x };
            var balanced = BlankCalculator.Calculate(bracket with { GeometricLengthMm = 1, Allowances = [a, b, c, d] });
            Near(1, balanced.BlankLengthMm!.Value, 0);
            Near(0, balanced.AllowanceTotalMm!.Value, 0);
            NoBlank(BlankCalculator.Calculate(bracket with { Allowances = [a, b] }), "BC-013");
            var half = first with { LengthMm = Math.ScaleB(1, -53) };
            var tie = BlankCalculator.Calculate(bracket with { GeometricLengthMm = 1, Allowances = [half] });
            Near(1, tie.BlankLengthMm!.Value, 0);
            var odd = BlankCalculator.Calculate(bracket with { GeometricLengthMm = double.BitIncrement(1), Allowances = [half] });
            Near(double.BitIncrement(double.BitIncrement(1)), odd.BlankLengthMm!.Value, 0);
            var fine = BlankCalculator.Calculate(bracket with { GeometricLengthMm = 1,
                Allowances = [first with { LengthMm = -1 }, last with { LengthMm = double.Epsilon }] });
            Near(double.Epsilon, fine.BlankLengthMm!.Value, 0);
        });

        Case("04-04 same profile identity: linear weight is independent of optional area evidence", () =>
        {
            var line = perMetre with { Section = MassSection.Profile("P"), LinearWeightKgPerM = 1.2 };
            foreach (var profile in new[] { MassSection.Profile("P", 41), MassSection.Profile("P", 41, "паспорт", "1"),
                MassSection.Profile("P", -1, "паспорт", "1"), MassSection.Profile("P", double.NaN, "паспорт", "1") })
            {
                var r = BlankCalculator.Calculate(new(500, profile, [], LinearWeight: line));
                Near(500, r.BlankLengthMm!.Value);
                Near(.6, r.ProductMassKg!.Value);
                Near(.6, r.BlankMassKg!.Value);
                Require(r.MassBasis == MassBasis.LinearWeight, "did not use the matching mass basis");
                if (profile.ActualAreaMm2 != 41 || profile.AreaVersion is null)
                    Require(r.SectionAreaMm2 is null, "accepted unsupported area");
            }
            var wrong = BlankCalculator.Calculate(new(500, MassSection.Profile("P2"), [], LinearWeight: line));
            Has(wrong, "BC-012");
            Require(wrong.BlankMassKg is null && wrong.BlankLengthMm == 500, "unrelated profile used");
        });

        Case("07-03 external linear weight cannot masquerade as a shipped published record", () =>
        {
            var forged = perMetre with { Kind = MaterialDataKind.Published };
            var r = BlankCalculator.Calculate(new(500, bracket.Section, [], LinearWeight: forged));
            Has(r, "BC-012");
            Require(r.ProductMassKg is null && r.BlankLengthMm == 500, "unverified linear source was promoted");
        });

        Case("07-03 published records have explicit product form and dimensional limits", () =>
        {
            var wire = DensityCatalog.All.Single(d => d.Designation.Contains("Cu-ETP"));
            var mbq = DensityCatalog.All.Single(d => d.Designation == "MBQ");
            var hrap = DensityCatalog.All.Single(d => d.State == "HRAP");
            var extrusion = DensityCatalog.All.Single(d => d.Designation == "EN AW-6063");
            foreach (var (density, section) in new[]
            {
                (wire, MassSection.Tube(30, 3)), (wire, MassSection.Rectangle(40, 6)),
                (mbq, MassSection.Round(19.99)), (mbq, MassSection.Round(100.01)), (mbq, MassSection.Square(50)),
                (mbq, MassSection.Rectangle(39, 6)), (mbq, MassSection.Rectangle(150, 5.9)),
                (mbq, MassSection.Rectangle(151, 50)), (mbq, MassSection.Rectangle(80, 50.01)),
                (hrap, MassSection.Round(10)), (hrap, MassSection.Rectangle(10, .299)),
                (hrap, MassSection.Rectangle(2000.1, 3)), (hrap, MassSection.Rectangle(100, 13.01)),
                (extrusion, MassSection.Round(30)), (extrusion, MassSection.Tube(30, 3))
            })
            {
                var r = BlankCalculator.Calculate(new(1000, section, [], Density: density));
                Has(r, "BC-012");
                Require(r.ProductMassKg is null && r.BlankMassKg is null && r.BlankLengthMm == 1000,
                    $"unsupported {density.Id} / {section.Kind} accepted");
            }
            var own = wire with { Kind = MaterialDataKind.User, Id = "local.tube", Source = "Измерение QA",
                Version = "2", State = "Труба" };
            foreach (var (density, section) in new[]
            {
                (wire, MassSection.Round(3)), (mbq, MassSection.Round(20)), (mbq, MassSection.Round(100)),
                (mbq, MassSection.Rectangle(40, 6)), (mbq, MassSection.Rectangle(150, 50)),
                (hrap, MassSection.Rectangle(20, .3)), (hrap, MassSection.Rectangle(2000, 13)),
                (extrusion, MassSection.Profile("P", 41, "паспорт QA", "1")), (own, MassSection.Tube(30, 3))
            })
                Require(BlankCalculator.Calculate(new(1000, section, [], Density: density)).BlankMassKg > 0,
                    $"valid {density.Id} / {section.Kind} excluded");
        });

        Case("NF-05 subnormal area must not silently bias an otherwise normal mass", () =>
        {
            var tiny = MassSection.Square(2e-162);
            var byArea = BlankCalculator.Calculate(new(1e300, tiny, [], Density: rho));
            Has(byArea, "BC-013");
            Require(byArea.SectionAreaMm2 is null && byArea.ProductMassKg is null &&
                byArea.BlankMassKg is null && byArea.BlankLengthMm == 1e300, "subnormal area yielded trusted mass");
            var byLine = BlankCalculator.Calculate(new(1e300, tiny, [],
                LinearWeight: perMetre with { Section = tiny, LinearWeightKgPerM = 1.2 }));
            Near(1.2, byLine.BlankMassKg!.Value / 1e297);
            var tinyDensity = BlankCalculator.Calculate(new(1e300, bracket.Section, [], Density: rho with
                { DensityKgPerM3 = double.Epsilon }));
            Has(tinyDensity, "BC-013");
            Require(tinyDensity.ProductMassKg is null && tinyDensity.BlankLengthMm == 1e300, "subnormal density used");
        });

        Case("07-03 Aurubis documented wire diameter is 2 to 18 mm inclusive", () =>
        {
            var wire = DensityCatalog.All.Single(d => d.Id == "aurubis.cu-etp");
            foreach (var d in new[] { 2d, 10d, 18d })
                Require(BlankCalculator.Calculate(new(1000, MassSection.Round(d), [], wire)).ProductMassKg > 0,
                    $"valid Aurubis diameter {d} rejected");
            foreach (var d in new[] { double.BitDecrement(2), double.BitIncrement(18), 1000d })
            {
                var r = BlankCalculator.Calculate(new(1000, MassSection.Round(d), [], wire));
                Has(r, "BC-012");
                Require(r.ProductMassKg is null && r.BlankLengthMm == 1000, "wire scope was overextended");
            }
        });

        Case("07-02 only Hydro and Aperam density records assert a 20 °C reference", () =>
        {
            foreach (var entry in DensityCatalog.All)
            {
                var expected = entry.Id is "hydro.en-aw-6063" or "aperam.hrap-304";
                Require(entry.Comment.Contains("20 °C") == expected, $"temperature of {entry.Id} not documented correctly");
            }
        });

        Case("07-04 local data cannot impersonate a published catalog identifier", () =>
        {
            foreach (var seed in DensityCatalog.All)
            foreach (var kind in new[] { MaterialDataKind.User, MaterialDataKind.Demonstration })
            foreach (var id in new[] { seed.Id, $" {seed.Id.ToUpperInvariant()} " })
            {
                var local = seed with { Id = id, Kind = kind, Source = "Проверка QA" };
                var density = BlankCalculator.Calculate(new(500, MassSection.Round(6), [], local));
                Has(density, "BC-012");
                Require(density.BlankLengthMm == 500 && density.BlankMassKg is null, "reserved density ID accepted");
                var line = perMetre with { Id = id, Kind = kind, Version = seed.Version };
                var weight = BlankCalculator.Calculate(new(500, bracket.Section, [], LinearWeight: line));
                Has(weight, "BC-012");
                Require(weight.ProductMassKg is null, "reserved ID reused by linear weight");
                var separate = local with { Id = $"qa.local.{seed.Id}" };
                Require(BlankCalculator.Calculate(new(500, MassSection.Round(6), [], separate)).BlankMassKg > 0,
                    "separately sourced local record rejected");
            }
        });

        Case("NF-04 compensated allowance sum and scale invariance", () =>
        {
            var rows = new[] { first with { LengthMm = 1e16 }, last with { LengthMm = .75 },
                first with { Id = "end3", LengthMm = -1e16 } };
            var r = BlankCalculator.Calculate(bracket with { Allowances = [.. rows] });
            Near(.75, r.AllowanceTotalMm!.Value, 0);
            var scaled = BlankCalculator.Calculate(bracket with { GeometricLengthMm = 397.6991118430775, Section = MassSection.Round(12),
                Allowances = [first with { LengthMm = 3 }, last with { LengthMm = 3 }] });
            Near(8 * .043854242144499465, scaled.ProductMassKg!.Value);
            Near(8 * .044515861557345476, scaled.BlankMassKg!.Value);
        });
    }
}
