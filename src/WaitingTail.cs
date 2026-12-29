using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DragonLauncher
{
    /// <summary>A settled camera with a live portrait and foreground lights.</summary>
    public sealed class WaitingTail : IDisposable
    {
        private Scene scene;
        private readonly bool reducedMotion;
        private readonly double interval, duration;
        private readonly Stopwatch clock = new Stopwatch();
        private readonly DispatcherTimer offlineTimer;
        private readonly int frameRate;
        private double startOffset;
        private bool usingComposition;
        internal bool UsingComposition { get { return usingComposition; } }
        private bool running, disposed;

        public FrameworkElement Element { get; private set; }

        public WaitingTail(string root, Settings settings, bool reduceMotion, double holdTime, bool preferDetailTextures = true)
            : this(root, settings, reduceMotion, holdTime, preferDetailTextures, null)
        {
        }

        internal WaitingTail(string root, Settings settings, bool reduceMotion, double holdTime, bool preferDetailTextures,
            Scene.WaitingAssets prepared)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            reducedMotion = reduceMotion;
            interval = settings.BlinkInterval;
            duration = settings.BlinkDuration;
            frameRate = settings.FrameRate;
            // Detached tests do not have a presentation source to drive them.
            offlineTimer = new DispatcherTimer(DispatcherPriority.Render);
            offlineTimer.Interval = TimeSpan.FromSeconds(1.0 / frameRate);
            offlineTimer.Tick += OnRendering;
            scene = new Scene(root, settings, reduceMotion, preferDetailTextures, true, prepared);
            scene.SetTime(Math.Max(0, Math.Min(settings.Duration, holdTime)));
            scene.SetWaitingEffectsTime(0, openness: 1.0);
            Element = new Viewbox
            {
                Stretch = Stretch.Uniform,
                Child = scene
            };
        }

        public void Start() { Start(0); }

        internal void Start(double offset)
        {
            if (disposed || running || reducedMotion) return;
            running = true;
            // The 80 ms opacity overlap starts before the hold point.
            // Keep motion in phase with the last frames still being decoded.
            startOffset = offset;
            clock.Restart();
            usingComposition = PresentationSource.FromVisual(scene) != null;
            if (usingComposition) CompositionTarget.Rendering += OnRendering;
            else offlineTimer.Start();
            OnRendering(this, EventArgs.Empty);
        }

        private void OnRendering(object sender, EventArgs e)
        {
            if (!running || disposed) return;
            double elapsed = startOffset + clock.Elapsed.TotalSeconds;
            double sample = Math.Round(elapsed * frameRate) / frameRate;
            double openness = Openness(sample, interval, duration);
            scene.SetWaitingEffectsTime(sample, openness: Math.Round(openness * 120) / 120);
        }

        public void Stop()
        {
            if (!running) return;
            running = false;
            if (usingComposition) CompositionTarget.Rendering -= OnRendering;
            usingComposition = false;
            offlineTimer.Stop();
            clock.Stop();
        }

        public void Dispose()
        {
            if (disposed) return;
            Stop();
            disposed = true;
            offlineTimer.Stop();
            offlineTimer.Tick -= OnRendering;
            var viewbox = Element as Viewbox;
            if (viewbox != null) viewbox.Child = null;
            if (scene != null) scene.ReleaseWaitingEffects();
            Element = null;
            scene = null;
        }

        private static double Smooth(double value)
        {
            value = Math.Max(0, Math.Min(1, value));
            return value * value * (3 - 2 * value);
        }

        // Keep the first blink at the configured interval. The later gaps
        // average one interval. The third gap admits one short after-blink.
        // Timed rather than random so export, playback and tests agree.
        private static readonly double[] Gaps = { 0.83, 1.21, 0.96, 1.17, 0.79, 1.04 };
        public static double Openness(double elapsed, double interval, double blinkDuration)
        {
            if (interval <= 0 || blinkDuration <= 0 || blinkDuration >= interval || elapsed < interval) return 1;
            double phase = (elapsed - interval) % (interval * Gaps.Length);
            double variation = Math.Min(1, 3 * (1 - blinkDuration / interval));
            for (int i = 0; i < Gaps.Length; i++)
            {
                double gap = interval * (1 + variation * (Gaps[i] - 1));
                if (phase < gap)
                {
                    if (phase < blinkDuration) return Blink(phase / blinkDuration);
                    double second = blinkDuration + 0.15;
                    if (i == 2 && gap > second + blinkDuration && phase > second)
                        return Blink((phase - second) / (0.78 * blinkDuration));
                    return 1;
                }
                phase -= gap;
            }
            return 1;
        }
        private static double Blink(double phase)
        {
            return phase < 0.38 ? 1 - Smooth(phase / 0.38) : Smooth((phase - 0.38) / 0.62);
        }

        public static double Openness(double elapsed, Settings settings, bool reduced)
        {
            return reduced ? 1 : Openness(elapsed, settings.BlinkInterval, settings.BlinkDuration);
        }

        /// <summary>Checks eye/light/hair isolation, reduced motion and cleanup without launching an app.</summary>
        public static int Verify(string root, Settings settings)
        {
            string folder = Path.Combine(root, "output", "tail-test");
            Directory.CreateDirectory(folder);
            var waiting = new WaitingTail(root, settings, false, settings.TailHoldTime);
            var scene = waiting.scene;
            scene.Measure(new Size(Scene.DesignWidth, Scene.DesignHeight));
            scene.Arrange(new Rect(0, 0, Scene.DesignWidth, Scene.DesignHeight));
            scene.UpdateLayout();
            BitmapSource open = Capture(scene);
            Save(open, Path.Combine(folder, "waiting-open.png"));
            BitmapSource repeatedOpen = Capture(scene);

            scene.EyeOpennessOverride = 0;
            scene.InvalidateVisual();
            scene.UpdateLayout();
            BitmapSource closed = Capture(scene);
            Save(closed, Path.Combine(folder, "waiting-blink.png"));
            Rect changedArea;
            int changed = CountDifferentPixels(open, closed, out changedArea);
            Rect repeatedArea;
            int staticChanges = CountDifferentPixels(open, repeatedOpen, out repeatedArea);
            scene.EyeOpennessOverride = 1;
            scene.InvalidateVisual();
            scene.SetWaitingEffectsTime(1.5, 1.5, 0, 0);
            scene.UpdateLayout();
            BitmapSource lights = Capture(scene);
            Save(lights, Path.Combine(folder, "waiting-lights-1.png"));
            scene.SetWaitingEffectsTime(3.0, 3.0, 0, 0);
            scene.UpdateLayout();
            BitmapSource laterLights = Capture(scene);
            Save(laterLights, Path.Combine(folder, "waiting-lights-2.png"));
            Rect lightArea;
            int lightChanges = CountDifferentPixels(open, lights, out lightArea);
            Rect laterLightArea;
            int laterLightChanges = CountDifferentPixels(lights, laterLights, out laterLightArea);
            // Orbit and progress are in front. Meteors cross the empty sky
            // behind the silhouette. No light may drift over the face or key.
            var lightRegions = new[] { new Rect(8, 214, 550, 288), new Rect(60, 640, 430, 65),
                new Rect(170, 467, 577, 178), new Rect(140, 6, 707, 216) };
            var fixedLights = new[] { new Rect(864, 38, 402, 669), new Rect(72, 32, 188, 50),
                new Rect(80, 507, 85, 128) };
            bool foregroundOnly = !lightArea.IsEmpty && !laterLightArea.IsEmpty &&
                CountDifferentPixelsWithin(open, lights, lightRegions) == lightChanges &&
                CountDifferentPixelsWithin(lights, laterLights, lightRegions) == laterLightChanges &&
                CountDifferentPixelsWithin(open, laterLights, fixedLights) == 0 &&
                lightChanges < Scene.DesignWidth * Scene.DesignHeight * 0.10;

            // Hold the eyes and lights still so these samples can only differ
            // in the hair. Broad protected regions also catch a moved ear,
            // face, horn, title or status text rather than merely a small diff.
            scene.SetWaitingEffectsTime(1.5, 0, 1.5, 0);
            scene.UpdateLayout();
            BitmapSource hair = Capture(scene);
            Save(hair, Path.Combine(folder, "waiting-hair-1.png"));
            scene.SetWaitingEffectsTime(4.5, 0, 4.5, 0);
            scene.UpdateLayout();
            BitmapSource laterHair = Capture(scene);
            Save(laterHair, Path.Combine(folder, "waiting-hair-2.png"));
            scene.SetWaitingEffectsTime(7.5, 0, 7.5, 0);
            scene.UpdateLayout();
            BitmapSource lastHair = Capture(scene);
            Save(lastHair, Path.Combine(folder, "waiting-hair-3.png"));
            Rect hairArea, laterHairArea, lastHairArea;
            int hairChanges = CountDifferentPixels(open, hair, out hairArea);
            int laterHairChanges = CountDifferentPixels(hair, laterHair, out laterHairArea);
            int lastHairChanges = CountDifferentPixels(laterHair, lastHair, out lastHairArea);
            Rect allowedHair = scene.WaitingHairArea;
            Rect earArea = scene.WaitingEarArea;
            var fixedRegions = new[]
            {
                earArea,
                scene.PortraitRegion(new Rect(902, 535, 184, 79)),
                scene.PortraitRegion(new Rect(1132, 676, 82, 81)),
                scene.PortraitRegion(new Rect(1119, 765, 107, 79)),
                scene.PortraitRegion(new Rect(555, 85, 98, 61)),
                new Rect(25, 18, 434, 154),
                new Rect(55, 260, 419, 109),
                new Rect(76, 416, 340, 74)
            };
            int fixedHairChanges = CountDifferentPixelsWithin(open, hair, fixedRegions) +
                CountDifferentPixelsWithin(open, laterHair, fixedRegions) +
                CountDifferentPixelsWithin(open, lastHair, fixedRegions);
            bool hairOnly = !hairArea.IsEmpty && !laterHairArea.IsEmpty && !lastHairArea.IsEmpty &&
                allowedHair.Contains(hairArea) && allowedHair.Contains(laterHairArea) && allowedHair.Contains(lastHairArea) &&
                fixedHairChanges == 0 && hairChanges < Scene.DesignWidth * Scene.DesignHeight * 0.3;
            scene.SetWaitingEffectsTime(0, 0, 0);
            scene.UpdateLayout();
            Rect resetArea;
            int resetChanges = CountDifferentPixels(open, Capture(scene), out resetArea);
            scene.SetWaitingEffectsTime(1.8, 0, 0, 1.8);
            scene.UpdateLayout();
            BitmapSource breath = Capture(scene);
            int faceChanges = CountDifferentPixelsWithin(open, breath,
                new[] { scene.PortraitRegion(new Rect(955, 529, 257, 307)) });
            int textChanges = CountDifferentPixelsWithin(open, breath,
                new[] { new Rect(30, 10, 430, 480) });
            bool expression = faceChanges > 400 && textChanges == 0;
            scene.SetWaitingEffectsTime(0);
            var reduced = new WaitingTail(root, settings, true, settings.TailHoldTime);
            reduced.scene.Measure(new Size(Scene.DesignWidth, Scene.DesignHeight));
            reduced.scene.Arrange(new Rect(0, 0, Scene.DesignWidth, Scene.DesignHeight));
            reduced.scene.UpdateLayout();
            BitmapSource reducedStart = Capture(reduced.scene);
            reduced.Start();
            reduced.scene.SetWaitingEffectsTime(3);
            reduced.scene.EyeOpennessOverride = Openness(settings.BlinkInterval + settings.BlinkDuration * 0.38, settings, true);
            reduced.scene.InvalidateVisual();
            reduced.scene.UpdateLayout();
            BitmapSource reducedEnd = Capture(reduced.scene);
            Save(reducedEnd, Path.Combine(folder, "waiting-reduced-motion.png"));
            Rect reducedArea;
            int reducedChanges = CountDifferentPixels(reducedStart, reducedEnd, out reducedArea);
            bool reducedStatic = reducedChanges == 0 && !reduced.running && !reduced.usingComposition && !reduced.offlineTimer.IsEnabled;
            reduced.Dispose();
            double frozenTime = scene.Time;
            waiting.Start();
            PumpDispatcher(TimeSpan.FromSeconds(Math.Max(0.14, 2.5 / settings.FrameRate)));
            bool timerAdvances = scene.WaitingEffectsTime.HasValue && scene.WaitingEffectsTime.Value > 0 &&
                scene.WaitingHairTime.HasValue && scene.WaitingHairTime.Value > 0 && scene.Time == frozenTime;
            waiting.Stop();
            double stoppedEffectsTime = scene.WaitingEffectsTime.Value;
            double stoppedHairTime = scene.WaitingHairTime.Value;
            PumpDispatcher(TimeSpan.FromMilliseconds(100));
            bool stoppedStable = !waiting.running && !waiting.usingComposition && !waiting.offlineTimer.IsEnabled && !waiting.clock.IsRunning &&
                scene.WaitingEffectsTime.Value == stoppedEffectsTime && scene.WaitingHairTime.Value == stoppedHairTime;
            waiting.Start();
            var priorElement = waiting.Element as Viewbox;
            waiting.Dispose();
            PumpDispatcher(TimeSpan.FromMilliseconds(60));
            bool cleanedUp = !waiting.running && !waiting.usingComposition && !waiting.offlineTimer.IsEnabled && !waiting.clock.IsRunning &&
                waiting.Element == null && waiting.scene == null && priorElement != null && priorElement.Child == null &&
                !scene.HasWaitingLayers && !scene.WaitingEffectsTime.HasValue && !scene.WaitingHairTime.HasValue;
            bool timings = Openness(0, settings, false) == 1 && Openness(settings.BlinkInterval - 0.01, settings, false) == 1 &&
                Openness(settings.BlinkInterval + settings.BlinkDuration * 0.38, settings, false) < 0.001 &&
                Openness(settings.BlinkInterval + settings.BlinkDuration + 0.01, settings, false) == 1 &&
                Openness(settings.BlinkInterval + settings.BlinkDuration * 0.38, settings, true) == 1;
            timings = timings && Openness(7.32 + 0.28 * 0.38, 4, 0.28) < 0.001 &&
                Openness(8.10, 4, 0.28) == 1 && Openness(12.16 + 0.43 + 0.28 * 0.78 * 0.38, 4, 0.28) < 0.001;
            bool eyeOnly = changedArea.Width < Scene.DesignWidth * 0.4 && changedArea.Height < Scene.DesignHeight * 0.5 && changed < Scene.DesignWidth * Scene.DesignHeight * 0.15;
            bool passed = open.PixelWidth == Scene.DesignWidth && open.PixelHeight == Scene.DesignHeight &&
                changed > 100 && staticChanges == 0 && timings && eyeOnly && lightChanges > 100 &&
                laterLightChanges > 100 && foregroundOnly && hairChanges > 100 && laterHairChanges > 100 &&
                lastHairChanges > 100 && expression && hairOnly && resetChanges == 0 && reducedStatic && timerAdvances && stoppedStable && cleanedUp;
            File.WriteAllText(Path.Combine(folder, "result.txt"),
                (passed ? "PASS" : "FAIL") + ": live waiting scene rendered at " + open.PixelWidth + "x" + open.PixelHeight +
                "; open/closed samples differ at " + changed + " pixels; changed-region=" + changedArea.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                "; repeated frozen-frame differences=" + staticChanges + "; timing checks=" + timings + "; eye-only check=" + eyeOnly + "; blink interval=" + settings.BlinkInterval.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                "s; duration=" + settings.BlinkDuration.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                "s; hold=" + settings.TailHoldTime.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "s.\n" +
                (foregroundOnly ? "PASS" : "FAIL") + ": moving lights change " + lightChanges + "/" + laterLightChanges +
                " pixels between samples; first light-region=" + lightArea.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                "; later light-region=" + laterLightArea.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                ". Only title, meteor paths and intro rail can change in isolation. Face and label remain fixed.\n" +
                (hairOnly && resetChanges == 0 ? "PASS" : "FAIL") + ": isolated hair samples change " +
                hairChanges + "/" + laterHairChanges + "/" + lastHairChanges + " pixels; regions=" +
                hairArea.ToString(System.Globalization.CultureInfo.InvariantCulture) + " / " +
                laterHairArea.ToString(System.Globalization.CultureInfo.InvariantCulture) + " / " +
                lastHairArea.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                "; allowed=" + allowedHair.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                "; protected face, ear, horn and text differences=" + fixedHairChanges +
                "; exact t=0 reset differences=" + resetChanges + "; film camera time remains fixed.\n" +
                (expression ? "PASS" : "FAIL") + ": isolated breath and focus change " + faceChanges +
                " face pixels and " + textChanges + " text-area pixels.\n" +
                (reducedStatic ? "PASS" : "FAIL") + ": reduced-motion pixel differences=" + reducedChanges + "; no timer runs.\n" +
                (timerAdvances && stoppedStable && cleanedUp ? "PASS" : "FAIL") + ": waiting timer advances=" + timerAdvances +
                "; film time fixed=" + (scene.Time == frozenTime) + "; Stop preserves the last frame=" + stoppedStable +
                "; Dispose stops and detaches timer, viewbox, scene and all waiting visuals=" + cleanedUp + ". App activation was not executed.");
            return passed ? 0 : 1;
        }

        /// <summary>Renders waiting frames for visual QA, without opening or activating an app.</summary>
        public static void RenderFrames(string root, Settings settings, string folder, double seconds, int framesPerSecond,
            bool reduced = false, bool preferDetailTextures = true)
        {
            if (seconds <= 0 || framesPerSecond < 1 || framesPerSecond > 60) throw new ArgumentOutOfRangeException("seconds");
            Directory.CreateDirectory(folder);
            using (var waiting = new WaitingTail(root, settings, reduced, settings.TailHoldTime, preferDetailTextures))
            {
                Scene sample = waiting.scene;
                sample.Measure(new Size(Scene.DesignWidth, Scene.DesignHeight));
                sample.Arrange(new Rect(0, 0, Scene.DesignWidth, Scene.DesignHeight));
                int frames = (int)Math.Ceiling(seconds * framesPerSecond);
                for (int i = 0; i < frames; i++)
                {
                    double time = i / (double)framesPerSecond;
                    sample.SetWaitingEffectsTime(time, openness: Openness(time, settings, reduced));
                    sample.UpdateLayout();
                    Save(Capture(sample), Path.Combine(folder, "waiting-" + i.ToString("D4") + ".png"));
                }
            }
        }

        private static void PumpDispatcher(TimeSpan duration)
        {
            var frame = new DispatcherFrame();
            var end = new DispatcherTimer(DispatcherPriority.Send) { Interval = duration };
            EventHandler stop = delegate { end.Stop(); frame.Continue = false; };
            end.Tick += stop;
            try { end.Start(); Dispatcher.PushFrame(frame); }
            finally { end.Stop(); end.Tick -= stop; }
        }

        private static BitmapSource Capture(Scene scene)
        {
            var bitmap = new RenderTargetBitmap((int)Scene.DesignWidth, (int)Scene.DesignHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(scene);
            bitmap.Freeze();
            return bitmap;
        }

        private static void Save(BitmapSource bitmap, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(path)) encoder.Save(file);
        }

        private static int CountDifferentPixels(BitmapSource first, BitmapSource second, out Rect changedArea)
        {
            int stride = first.PixelWidth * 4;
            var a = new byte[stride * first.PixelHeight];
            var b = new byte[stride * second.PixelHeight];
            first.CopyPixels(a, stride, 0);
            second.CopyPixels(b, stride, 0);
            int changed = 0;
            int minX = first.PixelWidth, minY = first.PixelHeight, maxX = -1, maxY = -1;
            for (int pixel = 0; pixel < a.Length; pixel += 4)
                if (a[pixel] != b[pixel] || a[pixel + 1] != b[pixel + 1] || a[pixel + 2] != b[pixel + 2] || a[pixel + 3] != b[pixel + 3])
                {
                    changed++;
                    int x = (pixel / 4) % first.PixelWidth;
                    int y = (pixel / 4) / first.PixelWidth;
                    minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
                }
            changedArea = changed == 0 ? Rect.Empty : new Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
            return changed;
        }
        private static int CountDifferentPixelsWithin(BitmapSource first, BitmapSource second, Rect[] regions)
        {
            int stride = first.PixelWidth * 4;
            var a = new byte[stride * first.PixelHeight];
            var b = new byte[stride * second.PixelHeight];
            first.CopyPixels(a, stride, 0);
            second.CopyPixels(b, stride, 0);
            int changed = 0;
            for (int y = 0; y < first.PixelHeight; y++)
                for (int x = 0; x < first.PixelWidth; x++)
                {
                    int pixel = y * stride + x * 4;
                    if (a[pixel] == b[pixel] && a[pixel + 1] == b[pixel + 1] &&
                        a[pixel + 2] == b[pixel + 2] && a[pixel + 3] == b[pixel + 3]) continue;
                    foreach (Rect region in regions)
                        if (region.Contains(new Point(x + 0.5, y + 0.5))) { changed++; break; }
                }
            return changed;
        }
    }
}
