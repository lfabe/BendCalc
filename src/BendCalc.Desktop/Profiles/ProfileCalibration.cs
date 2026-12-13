using BendCalc.Calculations;
using BendCalc.Infrastructure.Profiles;
using System.Globalization;
using System.Collections.Immutable;

using BendCalc.Desktop.Presentation;

namespace BendCalc.Desktop.Profiles;

public sealed record CalibrationReading(string Sample, CalculationOutcome<SheetCalibration> Outcome)
{
    public string Verdict => Outcome.Value is { } v
        ? $"BA {Numbers.Display(v.BendAllowanceMm, 6)} мм · BD {Numbers.Display(v.BendDeductionMm, 6)} мм · K {Numbers.Display(v.EffectiveK, 6)}" +
          (v.KUncertainty is { } u ? $" ± {Numbers.Display(u, 6)} (только по длине)" : "")
        : string.Join(Environment.NewLine, Outcome.Diagnostics.Select(d =>
            $"{d.Code}: {d.Reason} {d.Correction}" + (d.ObservedValue is { } observed ? $" Наблюдаемое значение: {Numbers.Display(observed, 6)}." : "")));
}

public static class ProfileCalibration
{
    public static CalibrationReading Evaluate(ProfileTrial trial) => new(trial.Id,
        SheetBend.Calibrate(trial.Geometry is { } g ? new SheetCalibrationInput(
            new((double)g.OutsideAMm,(double)g.OutsideBMm,(double)trial.ThicknessMm,(double)g.InsideRadiusMm,
                double.DegreesToRadians((double)trial.TurnDegrees), FlangeReference.OutsideVirtualApex),
            (double)trial.MeasuredLengthMm, g.ExcludesAllowances, (double?)g.LengthUncertaintyMm) : null));

    /// <summary>Adopt an exact saved calibration revision, within a single setup and bend direction.</summary>
    public static SheetTableSelection BuildTable(ProfileArchive archive,Guid id,int version,string fingerprint,BendConditions conditions,
        decimal thicknessMm,decimal insideRadiusMm,int direction,SheetTableQuantity quantity)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(conditions);
        var profile=archive.OpenPinned(id,version,fingerprint);
        var d=profile.Draft;
        if(string.IsNullOrWhiteSpace(d.Author))
            throw new ArgumentException("Для применения таблицы в расчёте в сохранённой записи нужен автор.");
        var scope=new ProfileScope(conditions.Material,conditions.MaterialState,conditions.Section,
            conditions.Machine,conditions.Tool,conditions.Process,conditions.Orientation);
        if(d.Scope!=scope || d.MethodId!=CalculationMethods.SheetInverse.Id || d.MethodVersion!=CalculationMethods.SheetInverse.Version)
            throw new ArgumentException("Условия гиба и версия методики не совпадают с сохранённым профилем.");
        if(thicknessMm<=0m || insideRadiusMm<0m || direction is not (-1 or 1) || quantity is not
            (SheetTableQuantity.KFactor or SheetTableQuantity.BendAllowance or SheetTableQuantity.BendDeduction))
            throw new ArgumentException("Нужны толщина, радиус, направление и ровно одна табличная величина.");
        if(d.Window is not { } window || thicknessMm<window.MinThicknessMm || thicknessMm>window.MaxThicknessMm)
            throw new ArgumentException("Толщина вне записанной области применимости.");
        var selected=d.Trials.Where(t=>t.ThicknessMm==thicknessMm &&
                t.Geometry?.InsideRadiusMm==insideRadiusMm && Math.Sign(t.TurnDegrees)==direction &&
                window.Contains(Math.Abs(t.TurnDegrees),thicknessMm))
            .GroupBy(t=>t.TurnDegrees).OrderBy(g=>g.Key).ToArray();
        var interpolation=d.Interpolation switch
        {
            ProfileInterpolation.ExactOnly=>InterpolationRule.ExactOnly,
            ProfileInterpolation.LinearBetweenRecordedNodes=>InterpolationRule.PiecewiseLinear,
            _=>throw new ArgumentException("Правило интерполяции не поддерживается.")
        };
        if(selected.Length<(interpolation==InterpolationRule.ExactOnly?1:2))
            throw new ArgumentException("Недостаточно разных углов для объявленного правила и данного направления.");
        var points=ImmutableArray.CreateBuilder<SheetTablePoint>(selected.Length);
        foreach(var batch in selected)
        {
            if(batch.Select(t=>(t.Geometry!.OutsideAMm,t.Geometry!.OutsideBMm)).Distinct().Skip(1).Any())
                throw new ArgumentException($"Угол {batch.Key}°: для одного узла нужны повторения с одинаковыми полками A и B.");
            var sum=0d;
            var count=0;
            foreach(var trial in batch)
            {
                var outcome=Evaluate(trial).Outcome;
                if(outcome.Value is not { } v)
                    throw new ArgumentException($"Замер «{trial.Id}» не прошёл численную проверку. Узел не применён.");
                var value=quantity switch
                {
                    SheetTableQuantity.KFactor=>v.EffectiveK,
                    SheetTableQuantity.BendAllowance=>v.BendAllowanceMm,
                    _=>v.BendDeductionMm
                };
                sum+=value;
                count++;
            }
            var average=sum/count;
            if(!double.IsFinite(average)) throw new ArgumentException("Среднее узла не представимо.");
            points.Add(new(double.DegreesToRadians((double)batch.Key),average));
        }
        if(points.Zip(points.Skip(1)).Any(pair=>pair.First.TurnRad>=pair.Second.TurnRad))
            throw new ArgumentException("Два различающихся угла неразличимы в точности расчёта.");
        var profileId=profile.Id.ToString("N");
        var profileVersion=profile.Version.ToString(CultureInfo.InvariantCulture);
        var sourceStatus=d.Evidence==ProfileEvidence.Demonstration?ProfileStatus.Demonstration:ProfileStatus.User;
        // Choosing the ordinate and reducing replicates is a new application decision, not
        // approval of the resulting table. Preserve the exact source identity and digest.
        var source=new ProfileReference(profileId,profileVersion,
            $"{d.Source} | Отпечаток записи {profile.Fingerprint}. Производная {quantity}: среднее сопоставимых образцов; статус источника не переносится.",
            d.Author,d.RecordedOn,sourceStatus);
        return new(profileId,profileVersion,new(source,conditions,(double)thicknessMm,(double)insideRadiusMm,
            AngleConvention.TurnRadians,quantity,points.MoveToImmutable(),interpolation));
    }

    public static decimal Parse(string? raw, string label)
    {
        var t = raw?.Trim().Replace(',', '.');
        if(t is not { Length:>0 and <=64 } ||
            !decimal.TryParse(t, NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ||
            Normalize(t)!=value.ToString("0.############################",CultureInfo.InvariantCulture))
            throw new FormatException($"Введите точно представимое число без разделителей тысяч: {label}.");
        return value;
    }

    private static string Normalize(string text)
    {
        var negative=text.StartsWith('-');
        var parts=text.TrimStart('+','-').Split('.');
        var whole=parts[0].TrimStart('0');
        var fraction=parts.Length==2?parts[1].TrimEnd('0'):"";
        return (negative&&(whole.Length!=0||fraction.Length!=0)?"-":"")+
            (whole.Length==0?"0":whole)+(fraction.Length==0?"":"."+fraction);
    }

    public static decimal? Optional(string? raw, string label) =>
        string.IsNullOrWhiteSpace(raw) ? null : Parse(raw,label);
}
