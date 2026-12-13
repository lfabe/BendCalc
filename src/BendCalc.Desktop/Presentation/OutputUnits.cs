using System.Globalization;

namespace BendCalc.Desktop.Presentation;

public enum OutputLengthUnit { Millimeter, Centimeter, Inch }
public enum OutputAngleUnit { Degree, Radian }
public enum OutputMassUnit { Kilogram, Gram }
public enum OutputSeparator { Comma, Point }

public sealed record OutputReading(double InternalValue,double? ConvertedValue,double? RoundedValue,string? RoundedText,string Unit)
{
    public string Display => RoundedText is null
        ?(Unit.Length==0?"не представимо":$"не представимо ({Unit})")
        :(Unit.Length==0?RoundedText:$"{RoundedText} {Unit}");
}

public sealed record OutputFormat(OutputLengthUnit LengthUnit=OutputLengthUnit.Millimeter,
    OutputAngleUnit AngleUnit=OutputAngleUnit.Degree,OutputMassUnit MassUnit=OutputMassUnit.Kilogram,
    int DecimalPlaces=4,OutputSeparator Separator=OutputSeparator.Comma)
{
    public const int MaxPlaces=10;
    public static OutputFormat Default { get; }=new();

    public void Validate()
    {
        if(!Enum.IsDefined(LengthUnit)||!Enum.IsDefined(AngleUnit)||!Enum.IsDefined(MassUnit)||
            !Enum.IsDefined(Separator)||DecimalPlaces is <0 or >MaxPlaces)
            throw new ArgumentException("Недопустимая настройка единиц, разделителя или точности вывода.");
    }

    public OutputReading Length(double mm)=>LengthUnit switch
    {
        OutputLengthUnit.Millimeter=>Read(mm,mm,"мм"),
        OutputLengthUnit.Centimeter=>Read(mm,mm/10,"см"),
        OutputLengthUnit.Inch=>Read(mm,mm/25.4,"дюйм"),
        _=>throw new ArgumentOutOfRangeException(nameof(LengthUnit))
    };

    public OutputReading Angle(double rad)=>AngleUnit switch
    {
        OutputAngleUnit.Degree=>Read(rad,double.RadiansToDegrees(rad),"°"),
        OutputAngleUnit.Radian=>Read(rad,rad,"рад"),
        _=>throw new ArgumentOutOfRangeException(nameof(AngleUnit))
    };

    public OutputReading Mass(double kg)=>MassUnit switch
    {
        OutputMassUnit.Kilogram=>Read(kg,kg,"кг"),
        OutputMassUnit.Gram=>Read(kg,kg*1000,"г"),
        _=>throw new ArgumentOutOfRangeException(nameof(MassUnit))
    };

    public OutputReading Area(double mm2)=>LengthUnit switch
    {
        OutputLengthUnit.Millimeter=>Read(mm2,mm2,"мм²"),
        OutputLengthUnit.Centimeter=>Read(mm2,mm2/100,"см²"),
        OutputLengthUnit.Inch=>Read(mm2,mm2/(25.4*25.4),"дюйм²"),
        _=>throw new ArgumentOutOfRangeException(nameof(LengthUnit))
    };

    public OutputReading Scalar(double value,string unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        if(unit.Length>32 || unit.Any(char.IsControl)) throw new ArgumentException("Недопустимая единица отображения.",nameof(unit));
        return Read(value,value,unit);
    }

    private OutputReading Read(double original,double converted,string unit)
    {
        Validate();
        if(!double.IsFinite(original)) throw new ArgumentException("Недопустимый исходный результат для отображения.");
        if(!double.IsFinite(converted)||(original!=0&&converted==0))
            return new(original,null,null,null,unit);
        double rounded=Math.Round(converted,DecimalPlaces,MidpointRounding.ToEven);
        if(rounded==0) rounded=0;
        var number=rounded.ToString("F"+DecimalPlaces,CultureInfo.InvariantCulture);
        return new(original,converted,rounded,Separator==OutputSeparator.Comma?number.Replace('.',','):number,unit);
    }
}

/// <summary>
/// Preferences alter only presentation. Geometry, evidence, comparison tolerances, feedback,
/// persisted source parameters, lengths sent to stock cutting and exported exact values use internal units.
/// </summary>
public static class OutputUnits
{
    private static OutputFormat format=OutputFormat.Default;
    public static OutputFormat Current=>Volatile.Read(ref format);
    public static event Action? Changed;
    public static void Choose(OutputFormat next)
    {
        ArgumentNullException.ThrowIfNull(next);
        next.Validate();
        if(Interlocked.Exchange(ref format,next)!=next) Changed?.Invoke();
    }
    public static OutputReading Length(double mm)=>Current.Length(mm);
    public static OutputReading Angle(double rad)=>Current.Angle(rad);
    public static OutputReading Mass(double kg)=>Current.Mass(kg);
    public static OutputReading Area(double mm2)=>Current.Area(mm2);
    public static OutputReading Scalar(double value,string unit)=>Current.Scalar(value,unit);
}
