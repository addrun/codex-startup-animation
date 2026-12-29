using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DragonLauncher
{
    // A moving lash over a stationary iris. Each column follows its own
    // upper-lid arc. Never rescale the iris or accumulate past frame pixels.
    internal sealed class EyeRig
    {
        internal const int Left = 785, Top = 464, Right = 1141, Bottom = 665;
        private const int Width = Right - Left, Height = Bottom - Top;
        private const int Stride = StarfallArt.Size;
        private readonly uint[] closed = new uint[Width * Height], half = new uint[Width * Height];
        private readonly double[] high = new double[Width], low = new double[Width], mid = new double[Width];
        private readonly int[] edges = new int[Width * Height];
        private static readonly int[] Knots = {
            785, 810, 840, 865, 884, 905, 925, 945, 965, 985, 1005, 1025, 1045, 1065, 1085, 1105, 1125, 1141
        };
        private static readonly int[] OpenArc = {
            575, 575, 574, 570, 565, 555, 545, 540, 536, 534, 533, 534, 538, 544, 550, 558, 568, 571
        };
        private static readonly int[] MidArc = {
            585, 586, 588, 586, 581, 578, 575, 573, 572, 571, 570, 569, 568, 568, 570, 573, 575, 576
        };
        private static readonly int[] ShutArc = {
            589, 589, 594, 596, 594, 594, 597, 600, 604, 605, 605, 602, 596, 588, 581, 576, 576, 577
        };

        private static double S(double x) { x = Math.Max(0, Math.Min(1, x)); return x * x * (3 - 2 * x); }
        internal static double Edge(int x, int y)
        {
            return S(Math.Min(x - Left, Right - 1 - x) / 17.0)
                * S(Math.Min(y - Top, Bottom - 1 - y) / 24.0);
        }

        public EyeRig(BitmapSource shut, BitmapSource middle)
        {
            var image = new FormatConvertedBitmap(shut, PixelFormats.Pbgra32, null, 0);
            image.CopyPixels(new System.Windows.Int32Rect(Left, Top, Width, Height), closed, Width * 4, 0);
            var partial = new FormatConvertedBitmap(middle, PixelFormats.Pbgra32, null, 0);
            partial.CopyPixels(new System.Windows.Int32Rect(Left, Top, Width, Height), half, Width * 4, 0);
            int knot = 0;
            for (int x = 0; x < Width; x++)
            {
                int px = Left + x;
                while (px > Knots[knot + 1]) knot++;
                double p = (px - Knots[knot]) / (double)(Knots[knot + 1] - Knots[knot]);
                high[x] = OpenArc[knot] + (OpenArc[knot + 1] - OpenArc[knot]) * p - Top;
                mid[x] = MidArc[knot] + (MidArc[knot + 1] - MidArc[knot]) * p - Top;
                low[x] = ShutArc[knot] + (ShutArc[knot + 1] - ShutArc[knot]) * p - Top;
                for (int y = 0; y < Height; y++)
                    edges[y * Width + x] = (int)Math.Round(256 * Edge(px, Top + y));
            }
        }

        private static uint Vertical(uint[] buffer, int col, int stride, double y)
        {
            y = Math.Max(0, Math.Min(Height - 1.001, y));
            int row = (int)y;
            int i = row * stride + col;
            return PortraitRig.Blend(buffer[i], buffer[i + stride], (int)((y - row) * 256 + 0.5));
        }

        internal void Compose(uint[] open, uint[] source, uint[] result, int frame)
        {
            int start = Top * Stride + Left;
            if (frame == 0 || frame == 120)
            {
                uint[] key = frame == 0 ? closed : open;
                for (int row = 0; row < Height; row++)
                    Array.Copy(key, frame == 0 ? row * Width : start + row * Stride, source, start + row * Stride, Width);
            }
            else
            {
                bool early = frame < 60;
                double f = (frame % 60) / 60.0;
                double weight = S(f);
                for (int x = 0; x < Width; x++)
                {
                    double from = early ? low[x] : mid[x], to = early ? mid[x] : high[x];
                    double delta = from - to;
                    double blend = S((x + Left - 886) / 46.0) * S((1106 - x - Left) / 40.0);
                    double lid = from - f * delta;
                    for (int y = 0; y < Height; y++)
                    {
                        int k = y * Width + x, i = start + y * Stride + x;
                        double d = y - lid;
                        // The lower lid and cornea do not move with the lash.
                        // Below the lash, expose the original iris directly.
                        double clear = S((d - 7) / 10) * blend;
                        double reveal = clear * (early ? S(f / 0.67) : 1.0);
                        double follow = S(y / (lid - 13)) * S((Height - y) / (Height - lid - 10));
                        double below = (1 - clear) * follow;
                        uint a = Vertical(early ? closed : half, x, Width, y + f * delta * below);
                        uint b = early ? Vertical(half, x, Width, y - (1 - f) * delta * below) :
                            Vertical(open, start + x, Stride, y - (1 - f) * delta * below);
                        uint color = PortraitRig.Blend(a, b, (int)(weight * 256 + 0.5));
                        color = PortraitRig.Blend(color, open[i], (int)(reveal * 256 + 0.5));
                        source[i] = PortraitRig.Blend(open[i], color, edges[k]);
                    }
                }
            }
            for (int y = 0; y < Height; y++)
                Array.Copy(source, start + y * Stride, result, start + y * Stride, Width);
        }
    }
}
