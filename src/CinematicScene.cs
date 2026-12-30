using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace DragonLauncher
{
    public sealed partial class Scene : FrameworkElement
    {
        public const double DesignWidth = 1280, DesignHeight = 720;
        public const int ExportWidth = 2560, ExportHeight = 1440;
        private readonly Settings settings;
        private readonly bool reducedMotion;
        private readonly BitmapSource opened, closed;
        private readonly StrokeTrace trace;
        private readonly StrokeTrace mesh;
        private readonly Typeface display = new Typeface(new FontFamily("DengXian, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        private readonly Typeface detail = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        private readonly Geometry editionGlyph;
        private readonly Geometry titleGlyph, greetingGlyph, englishGlyph;
        private readonly Brush displayFill;
        private readonly PortraitRig rig;
        private WriteableBitmap portraitBitmap;
        private readonly LightBloom bloom;
        private readonly Rect bloomArea;
        private BitmapSource bloomBitmap;
        private StrokeTrace.MotionFrame bloomLines, bloomMesh;
        private sealed class LightBloom : FrameworkElement
        {
            public Drawing Drawing;
            public Rect Area;
            protected override void OnRender(DrawingContext dc)
            {
                dc.PushTransform(new ScaleTransform(0.5, 0.5));
                dc.PushTransform(new TranslateTransform(-Area.X, -Area.Y));
                if (Drawing != null) dc.DrawDrawing(Drawing);
                dc.Pop(); dc.Pop();
            }
        }
        public double Time;
        private double? eyeOpennessOverride;
        public double? EyeOpennessOverride
        {
            get { return eyeOpennessOverride; }
            set
            {
                if (eyeOpennessOverride == value) return;
                eyeOpennessOverride = value;
                if (waitingPortraitLayer != null) RenderWaitingPortrait();
                else InvalidateVisual();
            }
        }
        private double? waitingEffectsTime, waitingLightTime, waitingHairTime, waitingBodyTime;
        private DrawingVisual waitingSkyLayer, waitingPortraitLayer, waitingForegroundLayer, waitingLightLayer;
        public double? WaitingEffectsTime { get { return waitingEffectsTime; } }
        public double? WaitingHairTime { get { return waitingHairTime; } }
        public bool HasWaitingLayers { get { return waitingPortraitLayer != null; } }

        // Only frozen WPF resources and plain pixel buffers cross the preparing
        // STA thread. No FrameworkElement or live visual is shared with it.
        internal sealed class WaitingAssets
        {
            internal BitmapSource Opened, Closed;
            internal Geometry Title, Greeting, English, Edition;
            internal PortraitRig Rig;
        }

        internal static WaitingAssets PrepareWaiting(string root, Settings config, bool reduced, double holdTime,
            Func<bool> cancelled)
        {
            if (cancelled()) return null;
            var scene = new Scene(root, config, reduced, true, true, null);
            try
            {
                if (cancelled()) return null;
                scene.SetTime(Math.Max(0, Math.Min(config.Duration, holdTime)));
                scene.EyeOpennessOverride = 1;
                scene.SetWaitingEffectsTime(0);
                scene.Measure(new Size(DesignWidth, DesignHeight));
                scene.Arrange(new Rect(0, 0, DesignWidth, DesignHeight));
                scene.UpdateLayout();
                if (cancelled()) return null;
                return cancelled() ? null : new WaitingAssets {
                    Opened = scene.opened, Closed = scene.closed, Title = scene.titleGlyph,
                    Greeting = scene.greetingGlyph, English = scene.englishGlyph, Edition = scene.editionGlyph, Rig = scene.rig
                };
            }
            finally { scene.ReleaseWaitingEffects(); }
        }

        protected override int VisualChildrenCount { get { return waitingLightLayer == null ? 0 : 4; } }
        protected override Visual GetVisualChild(int index)
        {
            if (waitingLightLayer == null) throw new ArgumentOutOfRangeException("index");
            if (index == 0) return waitingSkyLayer;
            if (index == 1) return waitingPortraitLayer;
            if (index == 2) return waitingForegroundLayer;
            if (index == 3) return waitingLightLayer;
            throw new ArgumentOutOfRangeException("index");
        }

        public Scene(string root, Settings config, bool reduced, bool preferDetailTextures = true)
            : this(root, config, reduced, preferDetailTextures, false, null)
        {
        }

        internal Scene(string root, Settings config, bool reduced, bool preferDetailTextures, bool waitingOnly, WaitingAssets prepared)
        {
            settings = config; reducedMotion = reduced;
            preferDetailTextures = preferDetailTextures && config.PreferDetailTextures;
            Width = DesignWidth; Height = DesignHeight;
            titleGlyph = prepared == null ? LetterGeometry("Codex", display, 143, 76, 240, -2.0) : prepared.Title;
            greetingGlyph = prepared == null ? LetterGeometry("欢迎主人回家", display, 26, 86, 421, 5.5) : prepared.Greeting;
            englishGlyph = prepared == null ? LetterGeometry("WELCOME HOME, MASTER", detail, 11, 88, 462, 2.05) : prepared.English;
            editionGlyph = prepared == null ? LetterGeometry("SILVER DRAGON", detail, 11.5, 115, 54, 3.0) : prepared.Edition;
            var textGradient = new LinearGradientBrush();
            textGradient.StartPoint = new Point(0, 0); textGradient.EndPoint = new Point(0.85, 1);
            textGradient.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#E1FFFE"), 0));
            textGradient.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#F6FDFF"), 0.46));
            textGradient.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#93D6F5"), 1));
            textGradient.Freeze(); displayFill = textGradient;
            if (prepared == null)
            {
                string folder = Path.GetDirectoryName(config.Image);
                StarfallArt.Register(LoadImage(root, config.Image, false), LoadImage(root, config.ClosedImage, false),
                    LoadImage(root, Path.Combine(folder, "dragon-starfall-horn-source.png"), false),
                    LoadImage(root, Path.Combine(folder, "dragon-pearl-dress.png"), false),
                    LoadImage(root, Path.Combine(folder, "dragon-pearl-horn.png"), false),
                    preferDetailTextures, out opened, out closed);
                var half = LoadImage(root, Path.Combine(folder, "dragon-starfall-half.png"), false);
                rig = new PortraitRig(opened, new EyeRig(closed, StarfallArt.Detail(half, preferDetailTextures)));
            }
            else { opened = prepared.Opened; closed = prepared.Closed; rig = prepared.Rig; }
            if (!waitingOnly && !reducedMotion)
            {
                // Match the full painted silhouette, including the cropped
                // horn, the star pendant and the folds of the sleeve.
                trace = new StrokeTrace(closed, new Rect(0, 0, opened.PixelWidth, opened.PixelHeight));
                mesh = BuildCurveMesh(closed);
                bloomArea = new Rect(0, 0, opened.PixelWidth, opened.PixelHeight);
                bloom = new LightBloom { Area = bloomArea, Width = Math.Ceiling(bloomArea.Width / 2), Height = Math.Ceiling(bloomArea.Height / 2),
                    Effect = new BlurEffect { Radius = 3.6, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality } };
                bloom.Measure(new Size(bloom.Width, bloom.Height));
                bloom.Arrange(new Rect(0, 0, bloom.Width, bloom.Height));
            }
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        }
        public static string ResolveTexturePath(string root, string relative, bool preferDetailTextures = true)
        {
            var file = Path.GetFullPath(Path.Combine(root, relative));
            if (preferDetailTextures)
            {
                string detail = Path.Combine(Path.GetDirectoryName(file), Path.GetFileNameWithoutExtension(file) + "-detail" + Path.GetExtension(file));
                if (File.Exists(detail)) return detail;
            }
            return file;
        }
        private static BitmapImage LoadImage(string root, string relative, bool preferDetailTextures)
        {
            var file = ResolveTexturePath(root, relative, preferDetailTextures);
            if (!File.Exists(file)) throw new FileNotFoundException("找不到动画素材，请保留 assets 文件夹。", file);
            var bitmap = new BitmapImage(); bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(file); bitmap.EndInit(); bitmap.Freeze(); return bitmap;
        }
        public void SetTime(double seconds)
        {
            double quantized = Math.Floor(Math.Max(0, seconds) * settings.FrameRate + 0.000001) / settings.FrameRate;
            if (Math.Abs(quantized - Time) < 0.000001) return;
            Time = quantized;
            if (waitingPortraitLayer != null)
            {
                RenderWaitingForeground();
                RenderWaitingPortrait();
                RenderWaitingLights();
            }
            InvalidateVisual();
        }
        // The independent clocks also let the offscreen tests hold every
        // other joint still while checking hair, breathing or title lights.
        public void SetWaitingEffectsTime(double seconds, double? lightSeconds = null,
            double? hairSeconds = null, double? bodySeconds = null, double? openness = null)
        {
            double quantized = WaitingClock(seconds, settings.FrameRate);
            double lightTime = WaitingClock(lightSeconds ?? seconds, settings.FrameRate);
            double hairTime = WaitingClock(hairSeconds ?? seconds, settings.FrameRate);
            double bodyTime = WaitingClock(bodySeconds ?? seconds, settings.FrameRate);
            bool lightChanged = waitingLightTime != lightTime;
            bool portraitChanged = waitingHairTime != hairTime || waitingBodyTime != bodyTime;
            if (openness.HasValue && openness != eyeOpennessOverride)
            {
                portraitChanged = true;
                eyeOpennessOverride = openness;
            }
            waitingEffectsTime = quantized;
            waitingLightTime = lightTime;
            waitingHairTime = hairTime;
            waitingBodyTime = bodyTime;
            if (waitingLightLayer == null)
            {
                waitingSkyLayer = new DrawingVisual();
                waitingPortraitLayer = new DrawingVisual();
                waitingForegroundLayer = new DrawingVisual();
                waitingLightLayer = new DrawingVisual();
                AddVisualChild(waitingSkyLayer);
                AddVisualChild(waitingPortraitLayer);
                AddVisualChild(waitingForegroundLayer);
                AddVisualChild(waitingLightLayer);
                RenderWaitingForeground();
                InvalidateVisual();
            }
            if (portraitChanged) RenderWaitingPortrait();
            if (lightChanged) RenderWaitingLights();
        }
        private double WaitingClock(double seconds, int frameRate)
        {
            // The blend starts just before the hold frame. Permit two extra
            // frame intervals of negative time for quantisation at low rates.
            return reducedMotion ? 0 : Math.Floor(Math.Max(-0.08 - 2.0 / frameRate, seconds)
                * frameRate + 0.000001) / frameRate;
        }
        private void RenderWaitingLights()
        {
            double t = FilmTime + waitingLightTime.Value;
            using (var sky = waitingSkyLayer.RenderOpen())
            {
                sky.PushClip(new RectangleGeometry(new Rect(0, 0, DesignWidth, DesignHeight)));
                sky.PushOpacity(SceneOpacity(FilmTime));
                PaintMeteors(sky, t);
                sky.Pop(); sky.Pop();
            }
            using (var dc = waitingLightLayer.RenderOpen())
            {
                dc.PushOpacity(SceneOpacity(FilmTime));
                PaintTitleLights(dc, t);
                PaintProgress(dc, t);
                dc.Pop();
            }
        }
        private void RenderWaitingForeground()
        {
            using (var dc = waitingForegroundLayer.RenderOpen())
            {
                double u = FilmTime;
                var screen = new Rect(0, 0, DesignWidth, DesignHeight);
                dc.PushClip(new RectangleGeometry(screen));
                dc.PushOpacity(SceneOpacity(u));
                PaintForeground(dc, u, screen);
                dc.Pop(); dc.Pop();
            }
        }
        private void RenderWaitingPortrait()
        {
            using (var dc = waitingPortraitLayer.RenderOpen())
            {
                double u = FilmTime;
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, DesignWidth, DesignHeight)));
                dc.PushOpacity(SceneOpacity(u) * Material(u));
                PaintPortrait(dc, CharacterRectangle(u), eyeOpennessOverride ?? 1,
                    PortraitPose.At(u + waitingBodyTime.Value, u + waitingHairTime.Value, reducedMotion));
                dc.Pop(); dc.Pop();
            }
        }
        public Rect PortraitRegion(Rect joint)
        {
            Rect frame = CharacterRectangle(FilmTime);
            double scale = frame.Width / StarfallArt.Size;
            var area = new Rect(frame.X + joint.X * scale, frame.Y + joint.Y * scale,
                joint.Width * scale, joint.Height * scale);
            return Rect.Intersect(new Rect(0, 0, DesignWidth, DesignHeight), area);
        }
        public Rect WaitingHairArea { get { return PortraitRegion(new Rect(0, 120, 1254, 1134)); } }
        public Rect WaitingEarArea { get { return PortraitRegion(new Rect(479, 650, 159, 37)); } }

        public void ReleaseWaitingEffects()
        {
            if (waitingLightLayer == null) return;
            using (waitingSkyLayer.RenderOpen()) { }
            using (waitingPortraitLayer.RenderOpen()) { }
            using (waitingForegroundLayer.RenderOpen()) { }
            using (waitingLightLayer.RenderOpen()) { }
            RemoveVisualChild(waitingSkyLayer);
            RemoveVisualChild(waitingPortraitLayer);
            RemoveVisualChild(waitingForegroundLayer);
            RemoveVisualChild(waitingLightLayer);
            waitingSkyLayer = waitingPortraitLayer = waitingForegroundLayer = waitingLightLayer = null;
            waitingEffectsTime = waitingLightTime = waitingHairTime = waitingBodyTime = null;
            portraitBitmap = null;
            InvalidateVisual();
        }
        private static double Clamp(double v) { return Math.Max(0, Math.Min(1, v)); }
        private static double Smooth(double v) { v = Clamp(v); return v * v * (3 - 2 * v); }
        private static double Ease(double v) { return 1 - Math.Pow(1 - Clamp(v), 3); }
        private static Brush ColorBrush(string hex) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        private static Brush Alpha(double alpha, byte r, byte g, byte b) { return new SolidColorBrush(Color.FromArgb((byte)(Clamp(alpha) * 255), r, g, b)); }
        private static Geometry LetterGeometry(string text, Typeface face, double size, double x, double y, double tracking)
        {
            var geometry = new GeometryGroup();
            foreach (char letter in text)
            {
                var formatted = new FormattedText(letter.ToString(), CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                    face, size, Brushes.White, 2.0);
                geometry.Children.Add(formatted.BuildGeometry(new Point(x, y)));
                x += formatted.WidthIncludingTrailingWhitespace + tracking;
            }
            geometry.Freeze(); return geometry;
        }
        private static StrokeTrace BuildCurveMesh(BitmapSource source)
        {
            int w = source.PixelWidth, h = source.PixelHeight;
            var bytes = new byte[w * h * 4];
            new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0).CopyPixels(bytes, w * 4, 0);
            Func<Point, bool> visible = p => p.X > 0 && p.Y > 0 && p.X < w && p.Y < h && bytes[((int)p.Y * w + (int)p.X) * 4 + 3] > 110;
            var result = new List<Point[]>();
                // Surface latitude/longitude curves follow the face; no planar triangle lattice.
                for (double row = -0.9; row <= 0.91; row += 0.085)
                {
                    double latitude = row;
                    PlotCurve(result, t =>
                    {
                        double u = (t * 2 - 1);
                        double spread = Math.Sqrt(1 - latitude * latitude);
                        return new Point(w * 0.975 + u * w * 0.35 * spread,
                            h * 0.43 + latitude * h * 0.325 + (45 + 22 * spread) * u * u * spread);
                    }, visible);
                }
                for (double column = -0.9; column <= 0.91; column += 0.095)
                {
                    double longitude = column;
                    PlotCurve(result, t =>
                    {
                        double v = t * 1.9 - 0.95;
                        return new Point(w * 0.975 + longitude * w * 0.35 * Math.Sqrt(1 - v * v),
                            h * 0.43 + v * h * 0.325 + 15 * longitude * longitude);
                    }, visible);
                }
                // Arched cross-sections add flow to the hair, while the source contours supply its real strands.
                for (double band = -0.02; band < 1; band += 0.044)
                {
                    double y = band;
                    PlotCurve(result, t => new Point(w * (0.015 + t * 0.76),
                        h * y + h * 0.045 * Math.Sin(t * Math.PI) + w * 0.015 * Math.Sin(t * 7 + y * 4)), visible);
                }
            return new StrokeTrace(result);
        }
        private static void PlotCurve(List<Point[]> curves, Func<double, Point> curve, Func<Point, bool> visible)
        {
            var points = new List<Point>();
            for (int i = 0; i <= 120; i++)
            {
                Point point = curve(i / 120.0);
                if (!visible(point))
                {
                    if (points.Count > 1) curves.Add(points.ToArray());
                    points.Clear(); continue;
                }
                points.Add(point);
            }
            if (points.Count > 1) curves.Add(points.ToArray());
        }
        private static double EyeOpening(double time)
        {
            double rise = Smooth((time - 3.43) / 1.38);
            double soften = Smooth((time - 5.84) / 0.52) * (1 - Smooth((time - 6.48) / 0.84));
            return rise * (1 - 0.105 * soften);
        }
        private static readonly Geometry LightStar = MakeStar();
        private static Geometry MakeStar()
        {
            var star = Geometry.Parse("M0,-1 C0.08,-0.20 0.16,-0.09 0.78,0 C0.16,0.09 0.08,0.20 0,1 C-0.08,0.20 -0.16,0.09 -0.78,0 C-0.16,-0.09 -0.08,-0.20 0,-1Z");
            star.Freeze();
            return star;
        }
        private static void Star(DrawingContext dc, double x, double y, double radius, double opacity)
        {
            dc.PushTransform(new TranslateTransform(x, y));
            dc.PushTransform(new ScaleTransform(radius, radius));
            dc.DrawGeometry(Alpha(opacity, 200, 251, 255), null, LightStar);
            dc.Pop(); dc.Pop();
        }
        private static void Bokeh(DrawingContext dc, double x, double y, double radius, double opacity)
        {
            var glow = new RadialGradientBrush();
            glow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(Clamp(opacity) * 255), 39, 178, 207), 0));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 25, 119, 177), 1));
            dc.DrawEllipse(glow, null, new Point(x, y), radius, radius);
        }
        private static Point Orbit(double angle)
        {
            return new Point(282 + 248 * Math.Cos(angle), 315 + 53 * Math.Sin(angle));
        }
        private void PaintTitleLights(DrawingContext dc, double t)
        {
            // The same orbital phase is sampled on the film and the live side.
            double enter = Smooth((t - 2.87) / 1.46);
            if (enter <= 0) return;
            dc.PushOpacity(enter);
            dc.PushTransform(new RotateTransform(-10, 282, 315));
            double phase = (t - 5.74) * 0.49;
            for (int i = 1; i <= 22; i++)
                dc.DrawLine(StrokePen(0.48 * (1 - i / 22.0), 113, 233, 252, 1.03),
                    Orbit(phase - i * 0.017), Orbit(phase - (i - 1) * 0.017));
            var star = Orbit(phase);
            Bokeh(dc, star.X, star.Y, 22, 0.58);
            Star(dc, star.X, star.Y, 6.0 + 1.8 * Math.Cos(2.5 * t), 1);
            dc.Pop();
            for (int i = 0; i < 12; i++)
            {
                double a = i * 1.76;
                double x = 98 + (i * 136 % 376) + Math.Sin(t * 0.43 + a) * 16;
                double y = 248 + (i * 65 % 222) + Math.Cos(t * 0.34 + a * 1.17) * 11;
                double pulse = 0.5 + 0.5 * Math.Sin(t * 1.17 + a);
                Bokeh(dc, x, y, 4 + i % 3 * 2 + pulse * 3.2, 0.09 + 0.27 * pulse);
                if (i % 3 == 0) Star(dc, x, y, 2.2 + pulse * 2.8, 0.4 + pulse * 0.52);
                else dc.DrawEllipse(Alpha(0.23 + 0.47 * pulse, 171, 240, 255), null, new Point(x, y), 1, 1);
            }
            double first = Smooth((t - 4.1) / 1.8);
            double glintX = t < 5.9 ? 22 + 510 * first : 277 + 255 * Math.Cos((t - 5.9) * 0.67);
            var glint = new LinearGradientBrush();
            glint.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
            glint.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(t < 5.9 ? 171 : 74), 255, 255, 255), 0.5));
            glint.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            dc.PushClip(titleGlyph);
            dc.PushTransform(new RotateTransform(15, glintX, 313));
            dc.DrawRectangle(glint, null, new Rect(glintX - 40, 216, 80, 196));
            dc.Pop(); dc.Pop(); dc.Pop();
        }
        private void PaintPortrait(DrawingContext dc, Rect rectangle, double awake, PortraitPose pose)
        {
            portraitBitmap = rig.Render(portraitBitmap, pose, awake);
            dc.PushTransform(new TranslateTransform(rectangle.X + pose.X, rectangle.Y + pose.Y));
            dc.PushTransform(new ScaleTransform(rectangle.Width / StarfallArt.Size, rectangle.Height / StarfallArt.Size));
            dc.PushTransform(new RotateTransform(pose.Tilt, 1145, 1060));
            dc.DrawImage(portraitBitmap, new Rect(0, 0, StarfallArt.Size, StarfallArt.Size));
            PaintExpression(dc, awake, pose);
            dc.Pop(); dc.Pop(); dc.Pop();
        }
        private static Point HornPoint(double x, double y)
        {
            return new Point(StarfallArt.HornX(x), StarfallArt.HornScale * y);
        }
        private static readonly Point[] HornRim = {
            HornPoint(614, 310), HornPoint(577, 279), HornPoint(535, 261), HornPoint(531, 229),
            HornPoint(517, 193), HornPoint(483, 155), HornPoint(494, 126), HornPoint(495, 93),
            HornPoint(472, 54), HornPoint(499, 10)
        };
        private static void PaintExpression(DrawingContext dc, double awake, PortraitPose pose)
        {
            double t = pose.Time;
            double warm = pose.Smile * 0.15;
            if (warm > 0)
            {
                var blush = new RadialGradientBrush();
                blush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * warm), 255, 129, 145), 0));
                blush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 130, 157), 1));
                dc.PushTransform(new RotateTransform(-8, 1020, 658));
                dc.DrawEllipse(blush, null, new Point(1012, 666), 109, 48);
                dc.Pop();
            }
            // Reflections are attached to the irises and disappear well before
            // the lashes meet. The warm pulse accompanies the welcome.
            double focus = Smooth((awake - 0.84) / 0.16);
            if (focus > 0)
            {
                double shimmer = Math.Pow(Math.Max(0, Math.Cos((t - 5.38) * 1.72)), 12);
                double sparkle = 0.52 + 0.29 * shimmer + 0.16 * Math.Sin(t * 2.32);
                double x = 1020 + 1.94 * pose.GazeX * focus;
                double y = 550 + 1.86 * pose.GazeY * focus;
                Bokeh(dc, x, y, 15.2, focus * sparkle * 0.55);
                Star(dc, x, y, 6.2 + 2.1 * shimmer, focus * sparkle);
                dc.DrawEllipse(Alpha(focus * (0.42 + 0.35 * shimmer), 234, 248, 255), null,
                    new Point(x - 22, y + 43), 2.1, 1.84);
            }
            // The polished metal catches the rim light just after the nod.
            double glint = Math.Pow(Math.Max(0, Math.Cos((t - 6.62) * 1.24)), 39);
            double gx = 758 + 2.58 * pose.Tassel, gy = 800 - 0.04 * pose.Tassel * pose.Tassel;
            Bokeh(dc, gx, gy, 25, 0.11 + 0.42 * glint);
            Star(dc, gx, gy, 5 + 12 * glint, 0.36 + 0.63 * glint);
            if (t > 2.68 && t < 4.71)
            {
                // Short travelling rim reflection on the painted left horn.
                double progress = (t - 2.68) / 2.03;
                double fade = Smooth(progress * 4) * Smooth((1 - progress) * 3);
                for (int i = 0; i < 26; i++)
                {
                    double s = progress * 1.27 - i * 0.011;
                    if (s < 0 || s > 1) continue;
                    double phase = s * (HornRim.Length - 1);
                    int part = Math.Min(HornRim.Length - 2, (int)phase);
                    Point point = HornRim[part] + (HornRim[part + 1] - HornRim[part]) * (phase - part);
                    double x = point.X, y = point.Y;
                    double a = fade * (1 - i / 26.0);
                    if (i % 3 == 0) Bokeh(dc, x, y, 20, a * 0.35);
                    dc.DrawEllipse(Alpha(0.58 * a, 180, 250, 255), null, new Point(x, y), 1.32, 1.75);
                }
            }
        }
        private static Pen StrokePen(double opacity, byte r, byte g, byte b, double width)
        {
            return new Pen(Alpha(opacity, r, g, b), width) {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        }
        private static void PaintLightPaths(DrawingContext dc, StrokeTrace.MotionFrame frame, double strength, bool surface)
        {
            // The broad bloom is blurred separately. These narrow strokes keep
            // the moving head and its tapered wake crisp inside that light.
            double width = surface ? 0.50 : 0.94;
            dc.DrawGeometry(null, StrokePen(strength * 0.09, 42, 206, 250, 2.0), frame.Lines);
            dc.DrawGeometry(null, StrokePen(strength * 0.93, 132, 235, 255, width), frame.Lines);
            dc.DrawGeometry(null, StrokePen(strength * 0.325, 41, 210, 255, 2.4), frame.Tail);
            dc.DrawGeometry(null, StrokePen(strength * 0.42, 166, 244, 255, width + 0.25), frame.Tail);
            dc.DrawGeometry(null, StrokePen(strength * 0.65, 203, 252, 255, width + 0.32), frame.Light);
            dc.DrawGeometry(null, StrokePen(strength, 239, 255, 255, width + 0.40), frame.Hot);
            foreach (Point head in frame.Heads)
            {
                Bokeh(dc, head.X, head.Y, surface ? 3.2 : 6, strength * 0.65);
                dc.DrawEllipse(Alpha(strength * 0.95, 233, 255, 255), null, head, surface ? 0.43 : 0.72, surface ? 0.43 : 0.72);
            }
        }
        private void PaintBloom(DrawingContext dc, StrokeTrace.MotionFrame lines, StrokeTrace.MotionFrame surface)
        {
            if (bloomBitmap == null || !Object.ReferenceEquals(lines, bloomLines) || !Object.ReferenceEquals(surface, bloomMesh))
            {
                var drawing = new DrawingGroup();
                using (var glow = drawing.Open())
                {
                    glow.DrawGeometry(null, StrokePen(0.18, 23, 161, 251, 2.8), surface.Lines);
                    glow.DrawGeometry(null, StrokePen(0.42, 23, 178, 255, 3.8), lines.Lines);
                    glow.DrawGeometry(null, StrokePen(0.75, 27, 197, 255, 5.8), lines.Tail);
                    glow.DrawGeometry(null, StrokePen(0.50, 75, 233, 255, 4.2), lines.Hot);
                }
                drawing.Freeze(); bloom.Drawing = drawing; bloom.InvalidateVisual(); bloom.UpdateLayout();
                var image = new RenderTargetBitmap((int)bloom.Width, (int)bloom.Height, 96, 96, PixelFormats.Pbgra32);
                image.Render(bloom); image.Freeze(); bloomBitmap = image;
                bloomLines = lines; bloomMesh = surface;
            }
            dc.DrawImage(bloomBitmap, new Rect(bloomArea.X, bloomArea.Y, bloom.Width * 2, bloom.Height * 2));
        }
        private void PaintWireframe(DrawingContext dc, Rect rectangle, double opacity, double progress, double meshProgress)
        {
            if (opacity <= 0 || trace == null || mesh == null) return;
            dc.PushOpacity(opacity);
            dc.PushTransform(new TranslateTransform(rectangle.X, rectangle.Y));
            dc.PushTransform(new ScaleTransform(rectangle.Width / opened.PixelWidth, rectangle.Height / opened.PixelHeight));
            var lines = trace.GetFrame(progress); var surface = mesh.GetFrame(meshProgress);
            // Taper contours at the same edge as the painted back hair.
            var taper = new LinearGradientBrush { EndPoint = new Point(1, 0) };
            taper.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            taper.GradientStops.Add(new GradientStop(Colors.White, 0.14));
            dc.PushOpacityMask(taper);
            PaintBloom(dc, lines, surface);
            PaintLightPaths(dc, surface, 0.38, true);
            PaintLightPaths(dc, lines, 1.0, false);
            dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
        }
        private static double TraceProgress(double u) { return Clamp((u - 0.21) / 2.31); }
        public string LineSample(double seconds)
        {
            var frame = trace.GetFrame(TraceProgress(seconds * 8 / settings.Duration));
            string heads = "";
            foreach (Point p in frame.Heads)
                heads += String.Format(CultureInfo.InvariantCulture, " ({0:F1},{1:F1})", p.X, p.Y);
            return String.Format(CultureInfo.InvariantCulture, "time={0:F3}s; visibleCurves={1}; revealedLength={2:F1}/{3:F1}; travellingHeads={4}; straightSegments={6}; curvedSegments={7}; sourcePositions:{5}",
                seconds, trace.StrokeCount, frame.RevealedLength, trace.TotalLength, frame.Heads.Length, heads, trace.StraightSegments, trace.CurvedSegments);
        }
        private double FilmTime { get { return reducedMotion ? 7.75 : Time * 8 / settings.Duration; } }
        private double SceneOpacity(double u)
        {
            // The launcher fades the live window. Never encode a black tail.
            return reducedMotion ? 1 : Ease(u / 0.26);
        }
        private double Material(double u) { return reducedMotion ? 1 : Smooth((u - 2.44) / 1.02); }
        private Rect CharacterRectangle(double u)
        {
            // Preserve aspect ratio. A single dolly move and a slow settling
            // ease leave the camera entirely still across the player handoff.
            double push = Smooth((u - 0.29) / 5.12);
            double settle = Smooth((u - 5.53) / 1.93);
            double size = 754 + 58 * push - 31 * settle;
            double right = 1295 - 6 * push;
            double bottom = 738 + 12 * push - 12 * settle;
            return new Rect(right - size, bottom - size, size, size);
        }
        private static void Mist(DrawingContext dc, double x, double y, double width,
            double height, byte a, byte r, byte g, byte b)
        {
            var glow = new RadialGradientBrush();
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(a, r, g, b), 0));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, r, g, b), 1));
            dc.DrawEllipse(glow, null, new Point(x, y), width, height);
        }
        private static void PaintSky(DrawingContext dc, double u)
        {
            // Depth comes from a pair of large defocused lights and small
            // stars on slower paths. There is no wrap at the film boundary.
            Mist(dc, 818, 290, 808, 661, 196, 18, 59, 91);
            Mist(dc, 612, 603, 584, 441, 148, 62, 56, 115);
            Mist(dc, 813, 731, 440, 260, 74, 117, 41, 104);
            Mist(dc, 48, 182, 395, 336, 76, 12, 57, 70);
            double brake = Clamp((u - 5.9) / 1.6);
            double skyTime = Math.Min(5.9, u) + 1.6 * brake * (1 - 0.5 * brake);
            for (int i = 0; i < 89; i++)
            {
                double x = 12 + ((i * 317 + 31 * i * i) % 1211) + 12 * Math.Sin(i * 7.2 + skyTime * 0.22);
                double y = 13 + (83 * i * i + 399 * i) % 694 - skyTime * (1 + i % 3);
                double pulse = 0.52 + 0.43 * Math.Sin(skyTime * (0.49 + 0.13 * (i % 6)) + i * 2.77);
                if (i % 6 == 0)
                    Bokeh(dc, x, y, 9 + i % 22, pulse * 0.23);
                else if (i % 9 == 1) Star(dc, x, y, 2.1 + pulse * 2.58, 0.25 + pulse * 0.49);
                else
                {
                    double radius = 0.49 + 0.23 * (i % 4);
                    dc.DrawEllipse(Alpha(0.07 + pulse * 0.4, 167, 232, 248), null, new Point(x, y), radius, radius);
                }
            }
        }
        private static Point Flight(int i, double t)
        {
            double angle = i * 2.39996;
            double x = 860 + Math.Cos(angle) * (768 + i % 4 * 70);
            double y = 354 + Math.Sin(angle) * (367 + i % 5 * 43);
            double endX = 997 + 219 * Math.Cos(angle * 2.8);
            double endY = 300 + 224 * Math.Sin(angle * 1.87);
            double bend = Math.Sin(t * Math.PI) * (92 + 18 * (i % 4));
            return new Point(x + t * (endX - x) - bend * Math.Sin(angle),
                y + t * (endY - y) + bend * Math.Cos(angle));
        }
        private static void PaintArrival(DrawingContext dc, double t)
        {
            if (t > 1.92) return;
            for (int i = 0; i < 51; i++)
            {
                double p = (t + 0.18 - 0.073 * (i % 10)) / (0.90 + 0.09 * (i % 6));
                if (p <= 0 || p >= 1) continue;
                double f = Smooth(p);
                double a = Math.Sin(p * Math.PI) * (0.45 + i % 4 * 0.14);
                var at = Flight(i, f);
                if (i % 3 != 0)
                {
                    for (int k = 1; k <= 8; k++)
                    {
                        double from = Smooth(Math.Max(0, p - k * 0.009));
                        double to = Smooth(Math.Max(0, p - (k - 1) * 0.009));
                        dc.DrawLine(StrokePen(a * (9 - k) / 13.0, 125, 228, 255, 0.85), Flight(i, from), Flight(i, to));
                    }
                }
                Bokeh(dc, at.X, at.Y, 9 + i % 10, a * 0.7);
                if (i % 5 == 1) Star(dc, at.X, at.Y, 6, a);
                else dc.DrawEllipse(Alpha(a, 183, 249, 255), null, at, 1.4, 1.4);
            }
        }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            double u = FilmTime;
            var screen = new Rect(0, 0, DesignWidth, DesignHeight);
            dc.PushClip(new RectangleGeometry(screen));
            dc.DrawRectangle(ColorBrush("#05111F"), null, screen);
            dc.PushOpacity(SceneOpacity(u));
            PaintSky(dc, u);
            if (!waitingEffectsTime.HasValue) PaintMeteors(dc, u);
            PaintArrival(dc, u);
            Rect characterRect = CharacterRectangle(u);
            double awaken = EyeOpening(u);
            if (reducedMotion) awaken = 1;
            if (EyeOpennessOverride.HasValue) awaken = Clamp(EyeOpennessOverride.Value);
            double material = Material(u);
            if (material > 0 && !waitingEffectsTime.HasValue)
            {
                dc.PushOpacity(material);
                PaintPortrait(dc, characterRect, awaken, PortraitPose.At(u, u, reducedMotion));
                dc.Pop();
            }
            if (material < 1)
            {
                PaintWireframe(dc, characterRect, (1 - material) * Ease(u / 0.3),
                    TraceProgress(u), Clamp((u - 1.16) / 1.36));
            }
            if (!waitingEffectsTime.HasValue)
            {
                PaintForeground(dc, u, screen);
                PaintTitleLights(dc, u);
                PaintProgress(dc, u);
            }
            dc.Pop(); dc.Pop();
        }
        private void PaintForeground(DrawingContext dc, double u, Rect screen)
        {
            // A soft crest behind the silhouette ties the last materialisation
            // highlight to the voice, then settles before the handoff.
            double flash = Math.Exp(-Math.Pow((u - 3.28) / 0.36, 2));
            double welcome = Math.Exp(-Math.Pow((u - 6.03) / 0.37, 2));
            Bokeh(dc, 822, 116, 284, 0.074 + 0.32 * flash + 0.13 * welcome);
            Mist(dc, 693, 496, 302, 287, (byte)(23 + 50 * flash + 15 * welcome), 90, 146, 252);
            var shade = new LinearGradientBrush { EndPoint = new Point(1, 0) };
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(40, 2, 9, 22), 0));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(15, 5, 12, 27), 0.4));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 8, 17, 39), 0.59));
            dc.DrawRectangle(shade, null, screen);

            dc.PushOpacity(Smooth(u / 0.91));
            dc.DrawEllipse(null, StrokePen(0.5, 137, 222, 246, 0.86), new Point(92, 62), 10.6, 10.6);
            Star(dc, 92, 62, 15.3, 0.96);
            Star(dc, 101.8, 54, 3.8, 0.95);
            dc.DrawGeometry(Alpha(0.81, 186, 227, 246), null, editionGlyph);
            dc.Pop();

            double enter = Smooth((u - 2.69) / 1.02);
            dc.PushOpacity(enter);
            dc.PushTransform(new RotateTransform(-10, 282, 315));
            dc.DrawEllipse(null, StrokePen(0.21, 135, 217, 244, 0.9), new Point(282, 315), 248, 53);
            dc.Pop();
            dc.PushClip(new RectangleGeometry(new Rect(57, 223, 465 * Ease((u - 2.69) / 1.26), 172)));
            dc.PushTransform(new TranslateTransform(0, 8 * (1 - enter)));
            dc.DrawGeometry(null, StrokePen(0.05, 71, 204, 240, 5.0), titleGlyph);
            dc.DrawGeometry(null, StrokePen(0.81, 162, 238, 250, 0.89), titleGlyph);
            dc.PushOpacity(Smooth((u - 3.44) / 0.95));
            dc.DrawGeometry(displayFill, null, titleGlyph);
            dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();

            double message = Smooth((u - 4.36) / 0.92);
            dc.PushOpacity(message);
            dc.PushTransform(new TranslateTransform(0, (1 - message) * 7));
            dc.DrawGeometry(ColorBrush("#E5F6FD"), null, greetingGlyph);
            dc.PushOpacity(Smooth((u - 4.63) / 0.9));
            dc.DrawGeometry(ColorBrush("#91BDCE"), null, englishGlyph);
            dc.Pop();
            double reach = Smooth((u - 4.75) / 1.05);
            double end = 301 + 98 * reach;
            var rule = new LinearGradientBrush { EndPoint = new Point(1, 0) };
            rule.GradientStops.Add(new GradientStop(Color.FromArgb(165, 143, 225, 255), 0));
            rule.GradientStops.Add(new GradientStop(Color.FromArgb(68, 112, 212, 249), 1));
            dc.DrawRectangle(rule, null, new Rect(301, 436.5, 98 * reach, 0.94));
            Bokeh(dc, end, 437, 11 + welcome * 18, 0.27 + 0.38 * welcome);
            Star(dc, end, 437, 5.4 + welcome * 4.7, reach);
            dc.Pop(); dc.Pop();
        }
    }
}
