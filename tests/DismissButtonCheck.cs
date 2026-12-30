using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DragonLauncher;

// Construct the actual splash trees without showing a window, playing media,
// attaching to a target, moving the mouse or activating a desktop application.
internal static class DismissButtonCheck
{
    private static void Check(bool passed, string name)
    {
        if (!passed) throw new InvalidOperationException(name);
        Console.WriteLine("PASS: " + name);
    }

    private static void Verify(Window window, Grid surface, string variant)
    {
        Button button = surface.Children.OfType<Button>().Single();
        // A never-shown Window is collapsed by WPF. Lay its content out
        // independently so hit testing does not skip the entire parent.
        window.Content = null;
        surface.Measure(new Size(1280, 720));
        surface.Arrange(new Rect(0, 0, 1280, 720));
        surface.UpdateLayout();
        double w = button.ActualWidth, h = button.ActualHeight;
        double expected = window is FilmSplash ? 35 * window.Width / Scene.DesignWidth : 35;
        Check(Math.Abs(w - expected) < 0.01 && Math.Abs(w - h) < 0.01,
            variant + "-square-target");
        Check(button.Focusable && button.IsTabStop &&
            !String.IsNullOrWhiteSpace(new ButtonAutomationPeer(button).GetName()), variant + "-accessible");
        bool hit = true;
        foreach (double x in new double[] { 1, w / 2, w - 1 })
        foreach (double y in new double[] { 1, h / 2, h - 1 })
        {
            var point = button.TranslatePoint(new Point(x, y), surface);
            Visual first = null;
            // InputHitTest skips an entire tree without a presentation
            // source. Walk rendered geometry, honoring input-transparent layers.
            VisualTreeHelper.HitTest(surface, delegate(DependencyObject item) {
                var element = item as UIElement;
                return element != null && (!element.IsHitTestVisible || element.Visibility != Visibility.Visible)
                    ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue;
            }, delegate(HitTestResult result) {
                first = result.VisualHit as Visual;
                return HitTestResultBehavior.Stop;
            }, new PointHitTestParameters(point));
            hit &= first == button;
        }
        Check(hit, variant + "-center-edges-and-corners");
        for (int scale = 1; scale <= 3; scale++)
        {
            int size = 35 * scale;
            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen())
                dc.DrawRectangle(new VisualBrush(button), null, new Rect(0, 0, size, size));
            var image = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            image.Render(drawing);
            byte[] pixels = new byte[size * size * 4];
            image.CopyPixels(pixels, size * 4, 0);
            int ink = 0;
            bool outsideEmpty = true;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int alpha = pixels[(y * size + x) * 4 + 3];
                if (alpha == 0) continue;
                ++ink;
                double limit = SystemParameters.HighContrast ? 13.5 : 6.5;
                outsideEmpty &= Math.Abs(x + 0.5 - size / 2.0) <= limit * scale &&
                    Math.Abs(y + 0.5 - size / 2.0) <= limit * scale;
            }
            Check(outsideEmpty && ink > 10 * scale * scale, variant + "-transparent-corners-" + scale + "x");
        }
        bool closed = false;
        window.Closed += delegate { closed = true; };
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
        Check(closed, variant + "-invoke-dismisses-preview");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().Name + ": " + ex.Message);
            return 1;
        }
    }
    private static int Run(string[] args)
    {
        string root = Path.GetFullPath(args[0]);
        Settings config = Settings.Load(root);
        config.AppId = ""; config.Exe = ""; config.SoundEnabled = false;
        var film = new FilmSplash(Path.Combine(root, config.VideoFile), config, true, true, null, false);
        Verify(film, (Grid)film.Content, "film");
        var fallback = new Splash(new Scene(root, config, true), config, true, null, true, true);
        Verify(fallback, (Grid)((Viewbox)fallback.Content).Child, "waiting");
        return 0;
    }
}
