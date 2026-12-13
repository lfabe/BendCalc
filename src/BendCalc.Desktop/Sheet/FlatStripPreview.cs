using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BendCalc.Calculations;
using BendCalc.Desktop.Presentation;

namespace BendCalc.Desktop.Sheet;

public sealed class FlatStripPreview : FrameworkElement
{
    private SheetStripResult? result;
    public SheetStripResult? Result
    {
        get=>result;
        set { result=value; InvalidateVisual(); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if(result is not { } r || ActualWidth<70 || ActualHeight<33) return;
        var culture=CultureInfo.GetCultureInfo("ru-RU");
        var font=new Typeface("Segoe UI");
        var dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ink=Brushes.DarkSlateGray;
        var label=new FormattedText($"Развёртка: {OutputUnits.Length(r.FlatLengthMm).Display}. "+(r.WidthMm is double w
            ?$"Ширина {OutputUnits.Length(w).Display} показана условно.":"Ширина не задана."),culture,FlowDirection.LeftToRight,font,12,ink,dpi)
        { MaxTextWidth=Math.Max(1,ActualWidth-30), Trimming=TextTrimming.CharacterEllipsis,MaxLineCount=1 };
        dc.DrawText(label,new(14,2));
        var width=ActualWidth-28;
        var height=Math.Max(9,ActualHeight-42);
        var band=new Rect(14,24,width,height);
        dc.DrawRectangle(Brushes.AliceBlue,new Pen(ink,1),band);
        dc.PushClip(new RectangleGeometry(band));
        foreach(var z in r.Zones)
        {
            var a=14+width*(z.StartMm/r.FlatLengthMm);
            var b=14+width*(z.EndMm/r.FlatLengthMm);
            var m=14+width*(z.CenterMm/r.FlatLengthMm);
            if(b>a) dc.DrawRectangle(Brushes.PaleTurquoise,null,new Rect(a,24,b-a,height));
            dc.DrawLine(new Pen(Brushes.Teal,1){ DashStyle=DashStyles.Dash },new(m,24),new(m,24+height));
        }
        dc.Pop();
    }
}
