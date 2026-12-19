using System;
using SkiaSharp;
using SkiaSharp.Views.Forms;

namespace Xamarin.GCSViews.FieldCheck
{
    /// <summary>
    /// Large, simple artificial horizon for checking the AHRS on the bench:
    /// tilt the plane and the horizon should follow.
    /// </summary>
    public class AttitudeView : SKCanvasView
    {
        public float Roll { get; private set; }
        public float Pitch { get; private set; }
        public float Heading { get; private set; }
        public bool HasData { get; private set; }

        static readonly SKColor Sky = new SKColor(0x2E, 0x7D, 0xC9);
        static readonly SKColor Ground = new SKColor(0x8A, 0x5A, 0x2B);
        static readonly SKColor Symbol = new SKColor(0xFF, 0xD5, 0x00);

        public AttitudeView()
        {
            PaintSurface += OnPaint;
        }

        public void Update(float roll, float pitch, float heading, bool hasData)
        {
            if (Math.Abs(roll - Roll) < 0.05 && Math.Abs(pitch - Pitch) < 0.05 &&
                Math.Abs(heading - Heading) < 0.2 && hasData == HasData)
                return;

            Roll = roll;
            Pitch = pitch;
            Heading = heading;
            HasData = hasData;
            InvalidateSurface();
        }

        void OnPaint(object sender, SKPaintSurfaceEventArgs e)
        {
            var canvas = e.Surface.Canvas;
            float w = e.Info.Width;
            float h = e.Info.Height;
            float cx = w / 2f;
            float cy = h / 2f;
            float unit = Math.Min(w, h);

            canvas.Clear(SKColors.Black);

            // pixels per degree of pitch: show roughly +-30 degrees
            float ppd = h / 60f;

            canvas.Save();
            canvas.ClipRect(new SKRect(0, 0, w, h));
            canvas.Translate(cx, cy);
            canvas.RotateDegrees(-Roll);
            canvas.Translate(0, Pitch * ppd);

            float big = Math.Max(w, h) * 3f;

            using (var sky = new SKPaint { Color = Sky, Style = SKPaintStyle.Fill })
                canvas.DrawRect(new SKRect(-big, -big, big, 0), sky);
            using (var ground = new SKPaint { Color = Ground, Style = SKPaintStyle.Fill })
                canvas.DrawRect(new SKRect(-big, 0, big, big), ground);

            using (var line = new SKPaint { Color = SKColors.White, StrokeWidth = Math.Max(2f, unit / 150f), IsAntialias = true, Style = SKPaintStyle.Stroke })
            using (var text = new SKPaint { Color = SKColors.White, TextSize = unit / 18f, IsAntialias = true })
            {
                canvas.DrawLine(-big, 0, big, 0, line);

                // pitch ladder every 10 degrees
                for (int deg = -60; deg <= 60; deg += 10)
                {
                    if (deg == 0)
                        continue;
                    float y = -deg * ppd;
                    float half = unit * (deg % 20 == 0 ? 0.18f : 0.10f);
                    canvas.DrawLine(-half, y, half, y, line);
                    if (deg % 20 == 0)
                    {
                        var label = Math.Abs(deg).ToString();
                        canvas.DrawText(label, half + unit * 0.02f, y + text.TextSize * 0.35f, text);
                    }
                }
            }

            canvas.Restore();

            // roll scale and pointer
            using (var scale = new SKPaint { Color = SKColors.White, StrokeWidth = Math.Max(2f, unit / 160f), IsAntialias = true, Style = SKPaintStyle.Stroke })
            {
                float r = unit * 0.42f;
                foreach (var deg in new[] { -60, -45, -30, -20, -10, 0, 10, 20, 30, 45, 60 })
                {
                    double a = (deg - 90) * Math.PI / 180.0;
                    float len = deg % 30 == 0 ? unit * 0.05f : unit * 0.03f;
                    canvas.DrawLine(cx + (float)Math.Cos(a) * r, cy + (float)Math.Sin(a) * r,
                        cx + (float)Math.Cos(a) * (r - len), cy + (float)Math.Sin(a) * (r - len), scale);
                }

                using (var pointer = new SKPaint { Color = Symbol, Style = SKPaintStyle.Fill, IsAntialias = true })
                using (var path = new SKPath())
                {
                    double a = (-Roll - 90) * Math.PI / 180.0;
                    float tipR = r - unit * 0.055f;
                    float baseR = r - unit * 0.10f;
                    double spread = 4 * Math.PI / 180.0;
                    path.MoveTo(cx + (float)Math.Cos(a) * tipR, cy + (float)Math.Sin(a) * tipR);
                    path.LineTo(cx + (float)Math.Cos(a - spread) * baseR, cy + (float)Math.Sin(a - spread) * baseR);
                    path.LineTo(cx + (float)Math.Cos(a + spread) * baseR, cy + (float)Math.Sin(a + spread) * baseR);
                    path.Close();
                    canvas.DrawPath(path, pointer);
                }
            }

            // fixed aircraft symbol
            using (var sym = new SKPaint { Color = Symbol, StrokeWidth = Math.Max(4f, unit / 60f), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round })
            {
                float wing = unit * 0.22f;
                float gap = unit * 0.05f;
                canvas.DrawLine(cx - wing, cy, cx - gap, cy, sym);
                canvas.DrawLine(cx + gap, cy, cx + wing, cy, sym);
                canvas.DrawLine(cx - gap, cy, cx, cy + gap * 0.8f, sym);
                canvas.DrawLine(cx, cy + gap * 0.8f, cx + gap, cy, sym);
            }

            // dim everything when there's no data, before drawing the label so it stays readable
            if (!HasData)
            {
                using (var dim = new SKPaint { Color = new SKColor(0, 0, 0, 140), Style = SKPaintStyle.Fill })
                    canvas.DrawRect(new SKRect(0, 0, w, h), dim);
            }

            // numbers
            using (var bg = new SKPaint { Color = new SKColor(0, 0, 0, 150), Style = SKPaintStyle.Fill })
            using (var text = new SKPaint { Color = SKColors.White, TextSize = unit / 13f, IsAntialias = true, FakeBoldText = true })
            {
                float pad = unit * 0.02f;
                string left = HasData ? $"R {Roll:0}°  P {Pitch:0}°" : "No attitude data";
                string right = HasData ? $"HDG {((Heading % 360) + 360) % 360:000}°" : "";

                float lw = text.MeasureText(left);
                canvas.DrawRect(new SKRect(0, h - text.TextSize - pad * 2, lw + pad * 2, h), bg);
                canvas.DrawText(left, pad, h - pad - text.TextSize * 0.15f, text);

                if (right.Length > 0)
                {
                    float rw = text.MeasureText(right);
                    canvas.DrawRect(new SKRect(w - rw - pad * 2, h - text.TextSize - pad * 2, w, h), bg);
                    canvas.DrawText(right, w - rw - pad, h - pad - text.TextSize * 0.15f, text);
                }
            }

        }
    }
}
