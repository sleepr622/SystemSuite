using System.Windows;
using System.Windows.Media;

namespace PerformanceStudio;

// One retained drawing per card. No animation timer, chart library or element per point.
public sealed class Meter : FrameworkElement
{
    private static DependencyProperty Paint(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(Meter), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AccentProperty = Paint(nameof(Accent));
    public static readonly DependencyProperty TrackProperty = Paint(nameof(Track));
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public bool HistoryEnabled { get; set; }
    private readonly double[] values = new double[30];
    private int count, cursor;
    public void Add(double? percent)
    {
        values[cursor] = percent.HasValue ? Math.Clamp(percent.Value / 100, 0, 1) : double.NaN;
        cursor = (cursor + 1) % values.Length;
        count = Math.Min(count + 1, values.Length);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 5 || h < 12 || count == 0) return;
        double latest = values[(cursor + 29) % 30];
        if (!HistoryEnabled)
        {
            for (int i=0; i<32; i++)
            {
                double x = i*w/32, width = Math.Max(1,w/32-2);
                dc.DrawRoundedRectangle(Track,null,new Rect(x,6,width,h-12),2,2);
                if (latest*32 > i)
                    dc.DrawRoundedRectangle(Accent,null,new Rect(x,6,width*Math.Min(1,latest*32-i),h-12),2,2);
            }
            return;
        }
        dc.DrawRoundedRectangle(Track,null,new Rect(0,0,w,4),2,2);
        if (latest>0) dc.DrawRoundedRectangle(Accent,null,new Rect(0,0,w*latest,4),2,2);
        var line = new Pen(Accent,2) { LineJoin=PenLineJoin.Round };
        var guide = new Pen(Track,1);
        dc.DrawLine(guide,new Point(0,h-3),new Point(w,h-3));
        dc.DrawLine(guide,new Point(0,(h+9)/2),new Point(w,(h+9)/2));
        Point? prev = null;
        for (int i=count-1;i>=0;i--)
        {
            double value = values[(cursor+29-i)%30];
            if (double.IsNaN(value)) { prev=null; continue; }
            var pt = new Point(w-3-(w-6)*i/29,h-3-value*(h-15));
            if (prev is Point p) dc.DrawLine(line,p,pt);
            if (i==0) dc.DrawEllipse(Accent,null,pt,2.6,2.6);
            prev = pt;
        }
    }
}
