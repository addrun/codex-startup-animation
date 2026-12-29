using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace DragonLauncher
{
    public sealed partial class Scene
    {
        // Each shooting star is behind the portrait. A narrow white core,
        // a blue envelope and sparse fragments fade at different rates.
        private static void Meteor(DrawingContext dc, double t, double start, double duration,
            double x, double y, double distance, double descent, double length, double strength)
        {
            double p = (t - start) / duration;
            if (p <= 0 || p >= 1) return;
            double light = strength * Smooth(p / 0.21) * Smooth((1 - p) / 0.34);
            double swept = p * (1.08 - 0.08 * p);
            double headX = x - swept * distance;
            double headY = y + swept * descent;
            double tail = length * Smooth(p / 0.32) * (0.65 + 0.35 * Smooth((1 - p) / 0.21));
            dc.PushTransform(new TranslateTransform(headX, headY));
            dc.PushTransform(new RotateTransform(-Math.Atan2(descent, distance) * 180 / Math.PI));
            var tailInk = new LinearGradientBrush { EndPoint = new Point(1, 0) };
            tailInk.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(248 * light), 219, 252, 255), 0));
            tailInk.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(131 * light), 111, 214, 255), 0.27));
            tailInk.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(45 * light), 143, 158, 255), 0.68));
            tailInk.GradientStops.Add(new GradientStop(Color.FromArgb(0, 145, 126, 255), 1));
            dc.DrawRectangle(tailInk, null, new Rect(0, -0.55, tail, 1.1));
            dc.PushOpacity(0.12);
            dc.DrawRectangle(tailInk, null, new Rect(0, -1.68, tail * 0.84, 3.36));
            dc.Pop();
            Bokeh(dc, 0, 0, 14, 0.62 * light);
            dc.DrawEllipse(Alpha(light, 232, 253, 255), null, new Point(0, 0), 2.35, 1.34);
            for (int i = 1; i <= 6; i++)
            {
                double k = (p * 2.3 + i * 0.618) % 1;
                double a = light * Math.Sin(Math.PI * k) * 0.48;
                dc.DrawEllipse(Alpha(a, 147, 221, 255), null,
                    new Point(k * tail * 0.96, (i % 2 == 0 ? 1 : -1) * (2 + i * 0.82) * k), 0.9, 0.54);
            }
            dc.Pop();
            Star(dc, 0, 0, 4.2 + 1.4 * Math.Sin(p * Math.PI), 0.79 * light);
            dc.Pop();
        }

        private static void PaintMeteors(DrawingContext dc, double t)
        {
            // Two quiet passages in the opening, then a longer, sparse loop
            // with no restart at the switch from video to live composition.
            double phase = t % 17.1;
            Meteor(dc, phase, 1.43, 1.52, 622, 25, 422, 164, 137, 0.68);
            Meteor(dc, phase, 4.84, 1.29, 629, 429, 332, 145, 99, 0.47);
            Meteor(dc, phase, 5.89, 1.64, 665, 22, 500, 183, 178, 0.90);
            Meteor(dc, phase, 6.31, 1.39, 673, 84, 339, 123, 84, 0.43);
            Meteor(dc, phase, 9.49, 1.37, 553, 497, 317, 123, 121, 0.46);
            Meteor(dc, phase, 13.72, 1.85, 685, 25, 408, 165, 148, 0.63);
        }

        private static readonly Typeface RailFont = new Typeface(new FontFamily("Consolas, Segoe UI"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        private static readonly Geometry RailLabel = LetterGeometry("INTRO", RailFont, 11.5, 82, 653, 1.8);
        private static readonly Geometry[] RailNumbers = BuildRailNumbers();
        private static Geometry[] BuildRailNumbers()
        {
            var labels = new Geometry[101];
            for (int i = 0; i <= 100; i++)
                labels[i] = LetterGeometry(i.ToString("D2", CultureInfo.InvariantCulture) + "%",
                    RailFont, 12, i == 100 ? 444 : 451.4, 651, 0.3);
            return labels;
        }

        private void PaintProgress(DrawingContext dc, double t)
        {
            // The percentage measures the visible film only. App readiness
            // is an independent event and may arrive before or after this.
            double until = Math.Min(settings.TailHoldTime, settings.Duration - 0.25) * 8 / settings.Duration;
            double p = reducedMotion ? 1 : Clamp(t / until);
            const double start = 83, y = 683, end = 473;
            double x = start + (end - start) * p;
            double settle = Smooth((t - until) / 0.54);
            dc.PushOpacity(Smooth(t / 0.59) * (1 - 0.34 * settle));
            dc.DrawGeometry(Alpha(0.79, 167, 212, 236), null, RailLabel);
            dc.DrawGeometry(Alpha(0.95, 177, 230, 246), null, RailNumbers[(int)Math.Floor(p * 100 + 0.00001)]);
            dc.DrawLine(StrokePen(0.32, 119, 182, 212, 1), new Point(start, y), new Point(end, y));
            if (p > 0)
            {
                var fill = new LinearGradientBrush(Color.FromRgb(89, 181, 221),
                    Color.FromRgb(188, 252, 254), 0);
                dc.DrawRoundedRectangle(fill, null, new Rect(start, y - 0.8, x - start, 1.6), 0.8, 0.8);
                Bokeh(dc, x, y, 13, 0.50 - 0.16 * settle);
                Star(dc, x, y, 5.8 + 1.9 * Math.Sin(settle * Math.PI), 1);
            }
            dc.Pop();
        }
    }
}
