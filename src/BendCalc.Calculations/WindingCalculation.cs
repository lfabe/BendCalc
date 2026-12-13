using System.Collections.Immutable;
using static BendCalc.Calculations.Validation;

namespace BendCalc.Calculations;

/// <summary>Analytic circular curves, controlled Archimedean quadrature and finite-turn separation.</summary>
public static class WindingCalculation
{
    public const int MaximumTurns = 4096;
    public const int MaximumPanels = 1_048_576;
    private const double PrecisionBudget = 128 * 2.2204460492503131e-16;
    private const string ScopeNote =
        "Круглое сечение. Участки оси сравниваются при угловом разносе от π. " +
        "Dmin — наименьшее расстояние между такими точками оси. Dmin−d не является зазором между сечениями. ";
    private const string RingScope =
        "Круглое сечение, осевой радиус больше половины диаметра материала. " +
        "У открытой дуги радиальные плоскости реза, концы не замыкаются автоматически.";

    private static MethodCard Card(string id, string title, string inputs, string formula, string scope, string example) =>
        new($"winding.{id}", "1.0.0", title, inputs + " Диаметр материала d (мм), начальный азимут (рад).",
            "Длина по оси, общая длина, подъём, конечный радиус, оценка погрешности и координаты (мм).",
            formula, scope, "BendCalc §8.4: геометрия окружности и развёртки цилиндра, интеграл длины в полярных координатах.",
            "Геометрический расчёт. Не определяет жёсткость, ресурс или применимость производственного процесса.", example);

    public static MethodCard Ring { get; } = Card("ring", "Замкнутое кольцо", "Осевой радиус R (мм).",
        "L = 2πR.", RingScope, "COIL: R=10 мм → L=20π мм.");

    public static MethodCard CircularArc { get; } = Card("arc", "Открытая круговая дуга",
        "Осевой радиус R (мм), знаковый поворот q (рад).",
        "L = R·|q|.", RingScope + " 0 < |q| < 2π.", "COIL: R=10 мм, q=π → L=10π мм.");

    public static MethodCard Archimedean { get; } = Card("archimedean", "Плоская спираль Архимеда",
        "Радиус r₀ (мм), b (мм/рад), знаковый поворот q (рад), абсолютная точность (мм), лимит интервалов.",
        "r(s)=r₀+b·s, s от 0 до q; L=|∫√(r(s)²+b²) ds|. Составная формула Симпсона с оценкой остатка.",
        ScopeNote + "Для спирали применяется консервативная проверка: если Dmin ≤ d, " +
        "разделение сечений не подтверждено. Радиус положителен во всём диапазоне, b ≠ 0.",
        "COIL: r₀=20 мм, b=3/π мм/рад, q=4π → L≈326,949963329309 мм.");

    public static MethodCard Helix { get; } = Card("cylindrical", "Цилиндрическая винтовая линия",
        "Осевой диаметр D (мм), шаг p со знаком (мм), число витков n (1), прямые и переходы (мм).",
        "L = n·√((πD)²+p²); подъём = n·p; Lобщ = L + Σпрямых + Σпереходов. " +
        "R=D/2, k=|p|/(2π), λ=(k/R)². При угловом разносе 2q нормальные диски соприкасаются при " +
        "H²=R²(1+λq·ctg q)²+k²(1+λ)q². Сравнение d/2 с минимумом H учитывает конечную длину.",
        ScopeNote + "Проверяются нормальные диски на конечном участке винтовой линии (n > 0, p ≠ 0). " +
        "Прямые и переходы заданы длинами, их пространственное положение не проверяется.",
        "COIL: D=20 мм, p=15 мм, n=2,5 → L≈161,493841996292 мм, подъём 37,5 мм.");

    public static ImmutableArray<MethodCard> All { get; } = [Ring, CircularArc, Archimedean, Helix];

    private static MethodCard Selection { get; } = Card("selection", "Выбор кривой", "Вид кривой.",
        "L = ∫ds.", "Выберите форму, не подменяя неизвестную кривую.", "COIL: окружность или открытая дуга.");

    public static CalculationOutcome<WindingResult> Calculate(WindingInput? input)
    {
        var method = input switch
        {
            RingInput => Ring, CircularArcInput => CircularArc,
            ArchimedeanInput => Archimedean, HelixInput => Helix, _ => Selection
        };
        CalculationOutcome<WindingResult> Reject(CalculationDiagnostic d) =>
            CalculationOutcome<WindingResult>.Invalid(method, d);

        if (input is null) return Reject(Missing(nameof(WindingInput)));
        var wire = input.WireDiameterMm;
        if (!Positive(wire)) return Reject(Length(nameof(input.WireDiameterMm)));
        if (!double.IsNormal(wire / 2)) return Reject(Arithmetic(nameof(input.WireDiameterMm)));
        if (!double.IsFinite(input.StartAngleRad))
            return Reject(InvalidAngle(nameof(input.StartAngleRad), "Укажите конечный начальный азимут в радианах."));

        double radius, finish, sweep, core, curvature, axialOrRadialRate = 0, radialRate = 0, rise = 0, error = 0;
        var panels = 0;
        var ends = new WindingEnds();
        switch (input)
        {
            case RingInput ring:
                radius = finish = curvature = ring.AxisRadiusMm;
                if (!Positive(radius)) return Reject(Radius(nameof(ring.AxisRadiusMm), "> 0"));
                sweep = Math.Tau;
                core = radius * sweep;
                break;
            case CircularArcInput arc:
                radius = finish = curvature = arc.AxisRadiusMm;
                if (!Positive(radius)) return Reject(Radius(nameof(arc.AxisRadiusMm), "> 0"));
                sweep = arc.SweepRad;
                if (!(Math.Abs(sweep) is > 0 and < Math.Tau))
                    return Reject(InvalidAngle(nameof(arc.SweepRad), "Для дуги нужно 0 < |q| < 2π. Для полного оборота выберите кольцо."));
                core = radius * Math.Abs(sweep);
                break;
            case ArchimedeanInput spiral:
                radius = spiral.StartRadiusMm;
                sweep = spiral.SweepRad;
                if (!Positive(radius)) return Reject(Radius(nameof(spiral.StartRadiusMm), "> 0"));
                if (!Positive(Math.Abs(sweep))) return Reject(InvalidAngle(nameof(spiral.SweepRad), "Укажите ненулевой поворот в радианах."));
                if (Math.Abs(sweep) > MaximumTurns * Math.Tau) return Reject(TurnLimit(nameof(spiral.SweepRad)));
                radialRate = spiral.RadialRateMmPerRad;
                axialOrRadialRate = Math.Abs(radialRate);
                if (!Positive(axialOrRadialRate))
                    return Reject(Scope(nameof(spiral.RadialRateMmPerRad), "Не задан конечный ненулевой рост радиуса.",
                        "Укажите изменение радиуса на радиан. Для постоянного радиуса выберите дугу или кольцо."));
                finish = Math.FusedMultiplyAdd(radialRate, sweep, radius);
                if (!double.IsFinite(finish) || finish == radius) return Reject(Arithmetic(nameof(WindingResult.EndRadiusMm)));
                if (finish <= 0) return Reject(Radius(nameof(WindingResult.EndRadiusMm), "> 0"));
                var h = double.Hypot(Math.Min(radius, finish), radialRate);
                var ratio = radialRate / h;
                curvature = h / (1 + ratio * ratio);
                if (Integrate(spiral, finish, out core, out error, out panels) is { } integrationError)
                    return Reject(integrationError);
                break;
            case HelixInput helix:
                if (!Positive(helix.AxisDiameterMm)) return Reject(Length(nameof(helix.AxisDiameterMm)));
                if (!Positive(Math.Abs(helix.PitchMm))) return Reject(Length(nameof(helix.PitchMm), "p ≠ 0"));
                if (!Positive(helix.Turns))
                    return Reject(InvalidAngle(nameof(helix.Turns), "Введите положительное число витков, допускается дробное."));
                if (helix.Turns > MaximumTurns) return Reject(TurnLimit(nameof(helix.Turns)));
                ends = helix.Ends ?? ends;
                if (CheckEnds(ends) is { } endError) return Reject(endError);
                radius = finish = helix.AxisDiameterMm / 2;
                sweep = Math.Tau * helix.Turns;
                rise = helix.PitchMm * helix.Turns;
                axialOrRadialRate = Math.Abs(helix.PitchMm) / Math.Tau;
                if (!double.IsNormal(rise) || !double.IsNormal(axialOrRadialRate))
                    return Reject(Arithmetic(nameof(WindingResult.RiseMm)));
                var speed = double.Hypot(radius, axialOrRadialRate);
                curvature = speed / (radius / speed);
                core = helix.Turns * double.Hypot(Math.PI * helix.AxisDiameterMm, helix.PitchMm);
                break;
            default:
                return Reject(Scope(nameof(WindingInput), "Неизвестный тип кривой.", "Выберите поддерживаемую форму."));
        }

        var straights = ends.StartStraightMm + ends.EndStraightMm;
        var transitions = ends.StartTransitionMm + ends.EndTransitionMm;
        var total = core + (straights + transitions);
        if (!double.IsNormal(core) || !double.IsNormal(total) || !Positive(curvature) || !Positive(radius))
            return Reject(Arithmetic(nameof(WindingResult.TotalLengthMm)));
        if (input is HelixInput && Math.Abs(curvature - wire / 2) <= PrecisionBudget * curvature)
            return Reject(UncertainContact(curvature));
        if (curvature <= wire / 2 || (curvature - wire / 2) <= PrecisionBudget * curvature)
            return Reject(Conflict(nameof(WindingResult.MinimumCurvatureRadiusMm), curvature,
                "Локальный радиус кривизны не обеспечивает положительный внутренний радиус материала."));

        double? minimum = null, gap = null;
        if (input is ArchimedeanInput or HelixInput && Math.Abs(sweep) >= Math.PI)
        {
            var separation = NearestTurns(Math.Min(radius, finish), Math.Abs(radialRate),
                axialOrRadialRate, Math.Abs(sweep));
            if (separation is not { } closest)
                return Reject(Arithmetic(nameof(WindingResult.MinimumTurnDistanceMm)));
            (minimum, gap) = closest;
            if (input is ArchimedeanInput &&
                closest.Distance - wire <= PrecisionBudget * Math.Max(closest.Distance, Math.Min(radius, finish)))
                return Reject(Conflict(nameof(WindingResult.MinimumTurnDistanceMm), closest.Distance,
                    "Положительный зазор не подтверждён консервативной проверкой спирали. " +
                    "Расстояние между точками оси само по себе не доказывает пересечения материала."));
        }

        double? critical = null;
        if (input is HelixInput wound &&
            CheckNormalDisks(wound, radius, axialOrRadialRate, curvature, minimum, out critical) is { } diskError)
            return Reject(diskError);

        if (input is not ArchimedeanInput) error = PrecisionBudget * total;
        // Retain exact integer turns instead of reconstructing them from rounded 2πn.
        var halfTurns = input is HelixInput cylinder ? 2 * cylinder.Turns : sweep / Math.PI;
        var points = Sample(input.StartAngleRad, halfTurns, radius, finish, rise);
        var closed = input is RingInput;
        if (points.IsDefaultOrEmpty || (points[0] == points[^1]) != closed)
            return Reject(Arithmetic(nameof(WindingResult.Waypoints)));
        return CalculationOutcome<WindingResult>.Geometric(method,
            new(core, straights, transitions, total, finish, rise, closed, points[0], points[^1], points, ends,
                error, panels, curvature, minimum, gap, minimum - wire, method.Applicability, critical));
    }

    // On the helix (R cos t, R sin t, k t), center the two normal disks at t = ±q.
    // Their planes meet at x = -k²q/(R sin q); symmetry minimizes the larger
    // center-to-intersection distance at y = z = 0. At sin q = 0 the planes are
    // parallel and distinct. For λ=(k/R)² the critical disk radius satisfies
    // H²/R² = (1 + λ q cot q)² + λ(1+λ)q², with H(0) = curvature radius ρ.
    // No q≥π is needed: its second term already exceeds H² at the first-turn
    // zero of 1+λ q cot q. On (0,π), sign(H') = sign(sin(2q) + 2λq).
    private static CalculationDiagnostic? CheckNormalDisks(HelixInput coil, double radius, double k,
        double curvature, double? axisMinimum, out double? critical)
    {
        critical = curvature; // local curvature was checked before considering distinct disks
        if (coil.Turns <= .5 || k >= radius) return null;
        var ratio = k / radius;
        var lambda = ratio * ratio;
        var halfDiameter = coil.WireDiameterMm / 2 / radius;
        if (!double.IsNormal(lambda) || !double.IsNormal(halfDiameter))
            return Arithmetic(nameof(WindingResult.CriticalDiskRadiusMm));

        var minimum = curvature / radius;
        var unresolved = false;
        var intersects = false;
        if (coil.Turns < 1)
        {
            // The finite endpoint may be the minimum even before a full turn.
            // Compare H·sin(q) to h·sin(q) without division. Using the missing
            // fraction of a turn avoids losing precision as q approaches π.
            var q = Math.PI * coil.Turns;
            var (sin, negCos) = double.SinCosPi(1 - coil.Turns);
            var a = Math.FusedMultiplyAdd(-lambda * q, negCos, sin);
            var b = ratio * double.Hypot(1, ratio) * q * sin;
            var lhs = double.Hypot(a, b);
            var rhs = halfDiameter * sin;
            var error = PrecisionBudget * (sin + Math.Abs(lambda * q * negCos) + b + rhs);
            if (!Positive(sin) || !Positive(lhs) || !Positive(rhs))
                return Arithmetic(nameof(WindingResult.CriticalDiskRadiusMm));
            intersects = lhs < rhs - error;
            unresolved = !intersects && lhs <= rhs + error;
            if (lhs < minimum * sin) minimum = lhs / sin;
        }

        // Only the larger stationary separation can minimize H. Resolve its
        // offset δ = 2π−2q directly: subtraction from 2π would erase tiny δ.
        // F increases up to acos(-λ); for small λ a tighter bracket suffices.
        double F(double delta) => Math.Sin(delta) - lambda * (Math.Tau - delta);
        var upper = lambda <= .125 ? 2 * Math.Tau * lambda : Math.Acos(-lambda);
        var peak = F(upper);
        var peakError = PrecisionBudget * (Math.Abs(Math.Sin(upper)) + lambda * (Math.Tau - upper));
        if (Math.Abs(peak) <= peakError) unresolved = true;
        else if (peak > 0)
        {
            var delta = Root(F, 0, upper);
            var slope = Math.Cos(delta) + lambda;
            if (!Positive(delta) || !Positive(slope))
                return Arithmetic(nameof(WindingResult.CriticalDiskRadiusMm));
            var rootError = 2 * PrecisionBudget * (Math.Sin(delta) + lambda * (Math.Tau - delta)) / slope;
            if (!Positive(rootError) || rootError >= slope / 2)
                return Arithmetic(nameof(WindingResult.CriticalDiskRadiusMm));
            var cutoff = Math.Tau * Math.Max(0, 1 - coil.Turns);
            var domainError = rootError + PrecisionBudget * cutoff;
            if (delta >= cutoff - domainError)
            {
                var q = Math.PI - delta / 2;
                var candidate = double.Hypot(Math.Sin(delta / 2), ratio * q);
                var error = rootError + PrecisionBudget * (candidate + halfDiameter);
                // When the root could lie just beyond the finite end, it cannot
                // establish an intersection by itself. Never clear uncertain contact.
                var inside = delta >= cutoff + domainError;
                if (inside && candidate < halfDiameter - error) intersects = true;
                else if (candidate <= halfDiameter + error) unresolved = true;
                if (delta >= cutoff) minimum = Math.Min(minimum, candidate);
            }
        }

        var threshold = radius * minimum;
        if (!Positive(threshold)) return Arithmetic(nameof(WindingResult.CriticalDiskRadiusMm));
        critical = threshold;
        if (intersects && axisMinimum is double spacing)
            return Conflict(nameof(WindingResult.MinimumTurnDistanceMm), spacing,
                FormattableString.Invariant($"Нормальные диски пересекаются. Критический радиус сечения: {threshold:R} мм. ") +
                "Расстояние между точками оси указано отдельно.");
        return unresolved || intersects ? UncertainContact(threshold) : null;
    }

    private static CalculationDiagnostic UncertainContact(double threshold) =>
        new("BC-013", DiagnosticSeverity.Error, nameof(WindingResult.CriticalDiskRadiusMm),
            "Вычислительная точность не позволяет подтвердить разделение нормальных сечений.",
            "Проверьте шаг, диаметр и число витков; касание не считается положительным зазором.", threshold, "мм");

    // Composite Simpson on θ∈[0,|q|], f=√(r²+b²).
    // |f''''| = |3 b⁶ (4r²−b²)/(r²+b²)^(7/2)| ≤ 12 |b| (|b|/hypot(r_min,b))^5.
    // The analytic truncation bound is combined with a separate floating-point budget.
    private static CalculationDiagnostic? Integrate(ArchimedeanInput input, double endRadius,
        out double length, out double estimatedError, out int panels)
    {
        length = estimatedError = 0;
        panels = 2;
        if (!Positive(input.AbsoluteToleranceMm) || input.MaxPanels is < 2 or > MaximumPanels)
            return Scope(nameof(input.AbsoluteToleranceMm), "Некорректная точность или лимит интегрирования.",
                $"Укажите положительную абсолютную точность и от 2 до {MaximumPanels} интервалов.");

        var angle = Math.Abs(input.SweepRad);
        var b = Math.Abs(input.RadialRateMmPerRad);
        var min = Math.Min(input.StartRadiusMm, endRadius);
        var max = Math.Max(input.StartRadiusMm, endRadius);
        var ratio = b / double.Hypot(min, b);
        var derivativeBound = 12 * b * Math.Pow(ratio, 5);
        var roundoff = PrecisionBudget * angle * double.Hypot(max, b);
        while (true)
        {
            var step = angle / panels;
            estimatedError = roundoff + angle * derivativeBound / 180 * Math.Pow(step, 4);
            if (Positive(estimatedError) && estimatedError <= input.AbsoluteToleranceMm) break;
            if (panels >= input.MaxPanels - input.MaxPanels % 2)
                return new("BC-013", DiagnosticSeverity.Error, nameof(input.AbsoluteToleranceMm),
                    "Запрошенная точность интегрирования недостижима при заданном лимите.",
                    "Увеличьте число интервалов или укажите более крупный допуск в мм.");
            panels = Math.Min(panels * 2, input.MaxPanels - input.MaxPanels % 2);
        }

        // Integrate from the smaller radius in both directions of travel to avoid
        // cancellation in the inner part of inward spirals. Kahan summation of positive terms.
        var sum = double.Hypot(min, b) + double.Hypot(max, b);
        double compensation = 0;
        var delta = angle / panels;
        for (var i = 1; i < panels; i++)
        {
            var ordinate = double.Hypot(Math.FusedMultiplyAdd(b, delta * i, min), b);
            var term = ((i & 1) == 0 ? 2 : 4) * ordinate - compensation;
            var next = sum + term;
            compensation = (next - sum) - term;
            sum = next;
        }
        length = delta / 3 * sum;
        return Positive(length) ? null : Arithmetic(nameof(WindingResult.CurveLengthMm));
    }

    // For a fixed angular separation u, the closest spiral pair starts at the inner radius;
    // a helix is translationally invariant along the screw. Thus for both curves
    // F(u) = distance² = k²u² + 2r(r+bu)(1−cos u), with b=0 on a helix.
    // Adjacent portions u<π are one continuous piece. For u>2π, F(u) ≥ k²u² > F(2π);
    // no later turn can win. The finite span may end before the first local minimum.
    private static (double Distance, double Gap)? NearestTurns(double radius, double growth, double rate, double span)
    {
        var scale = Math.Max(radius, rate);
        var r = radius / scale;
        var b = growth / scale;
        var k = rate / scale;
        if (!double.IsNormal(r * r) || !double.IsNormal(k * k)) return null;

        static (double Sin, double Cos) Trig(double u)
        {
            if (u == Math.PI) return (0, -1);
            var (sin, cos) = Math.SinCos(Math.Tau - u);
            return (-sin, cos);
        }

        double G(double u)
        {
            var (s, c) = Trig(u);
            return k * k * u + r * b * (1 - c) + r * (r + b * u) * s;
        }

        double Dg(double u)
        {
            var (s, c) = Trig(u);
            return k * k + 2 * r * b * s + r * (r + b * u) * c;
        }

        double Ddg(double u)
        {
            var (s, c) = Trig(u);
            return 3 * r * b * c - r * (r + b * u) * s;
        }

        var limit = Math.Min(span, Math.Tau);
        var best = double.PositiveInfinity;
        double gap = 0;
        void Consider(double u)
        {
            if (u < Math.PI || u > limit) return;
            var chord = 2 * Math.Sqrt(r * (r + b * u)) * Math.Sin((Math.Tau - u) / 2);
            var distance = double.Hypot(k * u, chord);
            if (distance < best) (best, gap) = (distance, u);
        }
        Consider(Math.PI);
        Consider(limit);

        // G=F'/2. On [π,3π/2], G'' grows from −3rb to a positive value;
        // it stays positive up to 2π. Therefore G' has one minimum, and G,
        // positive at both ends, has at most two roots. Isolate both rather
        // than trusting a local minimizer or sampled vertices.
        var trough = b == 0 ? Math.PI : Root(Ddg, Math.PI, 1.5 * Math.PI);
        if (Dg(trough) < 0)
        {
            var valley = Root(Dg, trough, Math.Tau);
            if (G(valley) < 0)
            {
                Consider(Root(G, Math.PI, valley));
                Consider(Root(G, valley, Math.Tau));
            }
            else if (G(valley) == 0) Consider(valley);
        }

        var result = best * scale;
        return Positive(result) ? (result, gap) : null;
    }

    private static double Root(Func<double, double> f, double low, double high)
    {
        var lowNegative = f(low) < 0;
        for (var i = 0; i < 64; i++)
        {
            var mid = low + (high - low) / 2;
            if (mid == low || mid == high) break;
            var y = f(mid);
            if (y == 0) return mid;
            if ((y < 0) == lowNegative) low = mid;
            else high = mid;
        }
        return low + (high - low) / 2;
    }

    private static ImmutableArray<WindingPoint> Sample(double start, double halfTurns,
        double radius, double finish, double rise)
    {
        var intervals = Math.Max(2, (int)Math.Ceiling(Math.Abs(halfTurns) * 24));
        var points = ImmutableArray.CreateBuilder<WindingPoint>(intervals + 1);
        var (s0, c0) = Math.SinCos(start);
        for (var i = 0; i <= intervals; i++)
        {
            var fraction = (double)i / intervals;
            var (s, c) = double.SinCosPi(i == intervals ? halfTurns : halfTurns * i / intervals);
            var r = i == intervals ? finish : Math.FusedMultiplyAdd(finish - radius, fraction, radius);
            var p = new WindingPoint(r * (c0 * c - s0 * s), r * (s0 * c + c0 * s), rise * fraction);
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(p.Z)) return [];
            points.Add(p);
        }
        return points.MoveToImmutable();
    }

    private static CalculationDiagnostic? CheckEnds(WindingEnds e)
    {
        if (!NonNegative(e.StartStraightMm)) return Length(nameof(e.StartStraightMm), "≥ 0");
        if (!NonNegative(e.EndStraightMm)) return Length(nameof(e.EndStraightMm), "≥ 0");
        if (!NonNegative(e.StartTransitionMm)) return Length(nameof(e.StartTransitionMm), "≥ 0");
        return NonNegative(e.EndTransitionMm) ? null : Length(nameof(e.EndTransitionMm), "≥ 0");
    }

    private static CalculationDiagnostic InvalidAngle(string parameter, string hint) =>
        new("BC-003", DiagnosticSeverity.Error, parameter, "Некорректный угловой параметр.", hint);

    private static CalculationDiagnostic TurnLimit(string parameter) =>
        Scope(parameter, "Превышена допустимая протяжённость кривой.",
            $"Предел одного расчёта: {MaximumTurns} оборотов.");

    private static CalculationDiagnostic Conflict(string parameter, double observed, string reason) =>
        new("BC-008", DiagnosticSeverity.Error, parameter, reason,
            "Проверьте сечение, радиус, шаг и протяжённость кривой.", observed, "мм");
}
