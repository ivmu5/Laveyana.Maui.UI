using Microsoft.Maui.Graphics;

namespace Laveyana.Maui.UI.Graphics;

/// <summary>Actual progress and decorative motion are separate. The moving
/// highlight never changes the reported percentage.</summary>
public sealed class UiProgressDrawable(Func<Color> color, bool ring) : IDrawable
{
    private const int RingSegments = 96;
    private static readonly (float X, float Y)[] RingPoints = Enumerable.Range(0, RingSegments + 1)
        .Select(index =>
        {
            double angle = -Math.PI / 2 + Math.Tau * index / RingSegments;
            return ((float)Math.Cos(angle), (float)Math.Sin(angle));
        }).ToArray();

    /// <summary>Actual progress fraction between zero and one.</summary>
    public double Value { get; set; }
    /// <summary>Normalized phase of the decorative highlight.</summary>
    public double Motion { get; set; }
    /// <summary>Whether to draw the progress indicator.</summary>
    public bool Active { get; set; }

    /// <summary>Renders the progress indicator into the supplied bounds.</summary>
    public void Draw(ICanvas canvas, RectF rect)
    {
        float w = rect.Width, h = rect.Height;
        if (w <= 0 || h <= 0 || !Active) return;
        Color accent=color()??Colors.Gray;
        float value = double.IsFinite(Value) ? (float)Math.Clamp(Value, 0, 1) : 0;
        if (ring)
        {
            float x=rect.X+w/2,y=rect.Y+h/2,r=Math.Max(1,Math.Min(w,h)/2-3);
            canvas.StrokeSize=3;
            canvas.StrokeColor=accent.WithAlpha(.18f);
            canvas.DrawCircle(x,y,r);
            int end = (int)Math.Ceiling(value * RingSegments);
            for (int i = 0; i < end; i++)
            {
                var from = RingPoints[i];
                var to = RingPoints[i + 1];
                if ((i + 1d) / RingSegments > value)
                {
                    double angle = -Math.PI / 2 + Math.Tau * value;
                    to = ((float)Math.Cos(angle), (float)Math.Sin(angle));
                }
                double d = Math.Abs(i / (double)RingSegments - Motion);
                canvas.StrokeColor = accent.WithAlpha((float)(.76 + .24 * Math.Max(0, 1 - Math.Min(d, 1 - d) * 12)));
                canvas.DrawLine(x + r * from.X, y + r * from.Y, x + r * to.X, y + r * to.Y);
            }
            return;
        }
        float radius=h/2;
        canvas.FillColor=accent.WithAlpha(.18f);
        canvas.FillRoundedRectangle(rect.X,rect.Y,w,h,radius);
        float filled=w*value;
        if(filled<=0)return;
        canvas.FillColor=accent;
        canvas.FillRoundedRectangle(rect.X,rect.Y,filled,h,Math.Min(radius,filled/2));
        // Soft highlight travels within the already completed fraction.
        float center=filled*(float)Motion;
        for(int i=-4;i<=4;i++)
        {
            float x=Math.Clamp(center+i*3,0,filled);
            float width=Math.Min(3,filled-x);
            if(width<=0)continue;
            canvas.FillColor=Colors.White.WithAlpha(.23f*(1-Math.Abs(i)/5f));
            canvas.FillRectangle(rect.X+x,rect.Y+h*.2f,width,h*.6f);
        }
    }
}
