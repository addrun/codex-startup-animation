using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DragonLauncher
{
    // All joints are in the coordinates of the supplied 1024 x 1536 portrait.
    // The movie, missing-video fallback and real-time scene use the same pose.
    internal struct PortraitPose
    {
        public double X, Y, Tilt, GazeX, GazeY, Smile, Ear, Wind, Time;
        public double Fringe, Side, Outer, Wisps, Back, Tassel, Right;
        private static double S(double value)
        {
            value = Math.Max(0, Math.Min(1, value));
            return value * value * (3 - 2 * value);
        }
        private static double Pulse(double time, double start, double peak, double end)
        {
            return S((time - start) / (peak - start)) * S((end - time) / (end - peak));
        }

        public static PortraitPose At(double time, double hairTime, bool reduced)
        {
            if (reduced) return new PortraitPose { Time = 7.75, Smile = 0.72 };
            var p = new PortraitPose { Time = time };
            double lift = S((time - 3.34) / 1.49);
            double response = Pulse(time, 5.79, 6.32, 7.15);
            double breathe = Math.Sin((time - 2.84) * 1.53);
            double awake = S((time - 2.52) / 1.25);
            // Neck leads the greeting. A quick, restrained dip eases back
            // before the handoff. Respiration continues with no phase reset.
            p.X = awake * (0.72 * Math.Sin(time * 1.16) + 0.65 * response);
            p.Y = awake * (3.9 * (1 - lift) + response * 3.1 - 1.6 * breathe);
            p.Tilt = awake * (0.59 * (1 - lift) + 0.13 * Math.Sin(time * 1.11 + 0.8)
                + 0.58 * response - 0.13 * Pulse(time, 6.48, 7.05, 7.61));
            // Brief adjustment of focus, then very occasional small glances.
            double seek = S((time - 4.02) / 0.48) * (1 - S((time - 4.96) / 0.41));
            double rest = Math.Max(0, time - 7.75) % 12.6;
            double glance = Pulse(rest, 1.48, 1.80, 2.83) - 0.68 * Pulse(rest, 6.21, 6.52, 7.49);
            p.GazeX = -3.55 * seek + 0.55 * Pulse(time, 5.22, 5.42, 5.75) - 1.8 * glance;
            p.GazeY = 3.0 * seek + 0.63 * glance;
            // One closed smile, held through the wait. No phoneme animation.
            p.Smile = S((time - 5.71) / 0.73) * (1 - 0.26 * S((time - 6.83) / 0.78));
            p.Ear = -4.7 * Pulse(time, 3.55, 3.88, 4.30) + 1.35 * Pulse(time, 4.01, 4.26, 4.62)
                - 2.85 * Pulse(time, 5.97, 6.19, 6.62) - 2.25 * Pulse(rest, 5.12, 5.34, 5.83);
            // Roots respond first. Let the fine tips settle later than the
            // heavy locks, and give the long side pendant a separate pendulum.
            double h = hairTime;
            p.Wind = S((h - 2.5) / 1.05);
            double gust = Pulse(h, 2.62, 3.71, 5.63);
            double lag = Pulse(h, 5.96, 6.59, 7.43);
            p.Fringe = p.Wind * (2.85 * Math.Sin(1.63 * h + 0.48) + 0.70 * Math.Sin(2.77 * h) - 1.6 * gust + lag);
            p.Side = p.Wind * (4.75 * Math.Sin(1.44 * h + 1.33) - 0.9 * Math.Sin(2.22 * h) - 2.6 * gust + 1.4 * lag);
            p.Outer = p.Wind * (9.7 * Math.Sin(1.24 * h + 1.98) + 1.8 * Math.Sin(2.08 * h) - 4.9 * gust);
            p.Wisps = p.Wind * (8.1 * Math.Sin(1.44 * h + 0.35) + 2 * Math.Sin(2.31 * h) - 4.4 * gust);
            p.Back = p.Wind * (9.7 * Math.Sin(1.12 * h + 2.47) + 1.4 * Math.Sin(1.87 * h) - 6.3 * gust + 2 * lag);
            p.Right = p.Wind * (3.43 * Math.Sin(1.39 * h + 0.55) + 0.81 * Math.Cos(2.01 * h));
            p.Tassel = awake * (1.82 * Math.Sin(time * 1.61 - 0.4) + 3.1 * Pulse(time, 6.27, 6.79, 7.4));
            return p;
        }
    }

    // A sparse skinning map for the original painted art. Store one local
    // influence per joint sample, not a second copy of every animation frame.
    // Adjacent regions are feathered to zero before reaching fixed anchors.
    internal sealed class PortraitRig
    {
        private const int Width = 1024, Height = 1536;
        private enum Joint { Outer, Wisp, Back, Side, Fringe, Right, Ear, Pendant, Smile, Iris, Count }
        private struct Sample
        {
            public int Index;
            public int Weight;
        }
        private readonly Sample[][] maps = new Sample[(int)Joint.Count][];
        private readonly uint[] plate = new uint[Width * Height];
        private readonly uint[] source, result;
        private readonly EyeRig eyes;
        private int lastEye = -1;
        private PortraitPose lastPose;
        private bool initialized;

        public PortraitRig(BitmapSource closed, EyeRig rig)
        {
            eyes = rig;
            if (closed.PixelWidth != Width || closed.PixelHeight != Height)
                closed = new TransformedBitmap(closed, new ScaleTransform(Width / (double)closed.PixelWidth, Height / (double)closed.PixelHeight));
            new FormatConvertedBitmap(closed, PixelFormats.Pbgra32, null, 0).CopyPixels(plate, Width * 4, 0);
            // The original long hair runs off the left edge of its canvas.
            // Taper only the cut ends, without fading the upper flyaways.
            for (int y = 835; y < 1220; y++)
                for (int x = 0; x < 135; x++)
                    plate[y * Width + x] = Blend(0, plate[y * Width + x], (int)(256 * Smooth(x / 135.0)));
            source = (uint[])plate.Clone();
            result = (uint[])plate.Clone();
            Bind(Joint.Outer, 24, 503, 292, 718, (x, y) =>
                Band(y, 503, 633, 684, 718) * Smooth((292 - x) / 156) * Smooth((x - 24) / 24));
            Bind(Joint.Wisp, 24, 711, 232, 900, (x, y) =>
                Band(y, 711, 756, 821, 900) * Smooth((Math.Min(226, 156 + Math.Abs(y - 754) * 0.86) - x) / 47)
                * Smooth((x - 24) / 23));
            Bind(Joint.Back, 1, 802, 379, 1184, (x, y) =>
                Band(y, 802, 927, 1003, 1184) * Smooth((366 - x) / 176) * Smooth((x - 15) / 55)
                * Smooth((x - 211 + (y - 802) * 1.3) / 76));
            Bind(Joint.Side, 232, 441, 498, 1038, (x, y) => {
                double center = 302 + Math.Max(0, y - 620) * 0.39;
                double width = y < 720 ? 61 : 72;
                double protect = 1 - Band(y, 608, 642, 716, 766) * Smooth((x - 318) / 32);
                return Band(y, 441, 690, 911, 1038) * Smooth((width - Math.Abs(x - center)) / (width * 0.66))
                    * protect * Smooth((x - 263) / 37);
            });
            Bind(Joint.Fringe, 365, 383, 617, 698, (x, y) => {
                double edge = 422 + Math.Max(0, y - 538) * 0.71;
                double end = 615 - 32 * Band(y, 534, 586, 642, 674);
                double tip = Band(x, 379, 437, 548, end) * Smooth((x - edge + 38) / 50);
                double lower = 638 + 0.36 * (x - 420);
                return tip * Smooth((y - 383) / 237) * Smooth((Math.Min(698, lower) - y) / 31);
            });
            Bind(Joint.Right, 665, 434, 802, 1040, (x, y) =>
                Band(y, 434, 689, 899, 1040) * Band(x, 666, 729, 762, 802)
                * (1 - Band(y, 548, 580, 643, 689) * Smooth((741 - x) / 39)));
            Bind(Joint.Ear, 147, 699, 273, 799, (x, y) =>
                Band(y, 699, 739, 767, 799) * Band(x, 147, 175, 186, 273));
            Bind(Joint.Pendant, 789, 657, 899, 896, (x, y) =>
                Band(x, 789, 813, 865, 899) * Band(y, 657, 848, 869, 896));
            Bind(Joint.Smile, 498, 733, 629, 822, (x, y) =>
                Smooth(1 - Math.Abs(y - (789 - (x - 526) * 0.278)) / 26)
                * (Smooth(1 - Math.Abs(x - 530) / 31) + 1.06 * Smooth(1 - Math.Abs(x - 595) / 32)));
            Bind(Joint.Iris, 378, 588, 692, 707, (x, y) => {
                bool left = x < 533;
                double dx = x - (left ? 441 : 641);
                double dy = y - (left ? 678 : 622);
                double tilt = left ? 0.09 : 0.25;
                // Stay inside the lashes. The translation fades out into the
                // sclera, so the lid does not slide with the pupil.
                return Smooth((52 - Math.Abs(dx)) / 18) *
                    Band(dy + dx * tilt, -18 + dx * dx * 0.003, -8 + dx * dx * 0.003,
                        12 - dx * dx * 0.005, 22 - dx * dx * 0.005);
            });
            moving = MovingPixels();
        }
        private static double Smooth(double v)
        {
            v = Math.Max(0, Math.Min(1, v));
            return v * v * (3 - 2 * v);
        }
        private static double Band(double v, double start, double full, double release, double end)
        {
            return Smooth((v - start) / (full - start)) * Smooth((end - v) / (end - release));
        }
        private void Bind(Joint joint, int left, int top, int right, int bottom, Func<double, double, double> weight)
        {
            var samples = new List<Sample>();
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    int w = (int)Math.Round(256 * weight(x, y));
                    if (w > 0) samples.Add(new Sample { Index = y * Width + x, Weight = w });
                }
            maps[(int)joint] = samples.ToArray();
        }
        // The mutable composition state is plain managed data. Prepare it on
        // the worker, then transfer sole ownership to the UI dispatcher.
        private struct Offset { public int X, Y; }
        private readonly Offset[] offsets = new Offset[Width * 1184];
        private readonly int[] moving;
        private int[] MovingPixels()
        {
            var indices = new List<int>();
            foreach (Sample[] samples in maps)
                foreach (var item in samples) offsets[item.Index].X = 1;
            for (int i = 0; i < offsets.Length; i++)
                if (offsets[i].X != 0) { indices.Add(i); offsets[i].X = 0; }
            return indices.ToArray();
        }
        private void Move(Joint joint, double x, double y)
        {
            int dx = (int)Math.Round(-x * 256), dy = (int)Math.Round(-y * 256);
            if (dx == 0 && dy == 0) return;
            foreach (var sample in maps[(int)joint])
            {
                offsets[sample.Index].X += dx * sample.Weight;
                offsets[sample.Index].Y += dy * sample.Weight;
            }
        }
        internal static uint Blend(uint a, uint b, int f)
        {
            // Pairs of pre-multiplied colour channels, 8-bit linear weights.
            const uint mask = 0x00ff00ff;
            uint w = (uint)f, k = 256 - w;
            uint rb = (a & mask) * k + (b & mask) * w + 0x00800080;
            uint ag = ((a >> 8) & mask) * k + ((b >> 8) & mask) * w + 0x00800080;
            return ((rb >> 8) & mask) | (ag & 0xff00ff00);
        }
        private void Skin()
        {
            foreach (int i in moving)
            {
                int sx = (offsets[i].X + 128) >> 8, sy = (offsets[i].Y + 128) >> 8;
                offsets[i].X = offsets[i].Y = 0;
                int a = i + (sx >> 8) + (sy >> 8) * Width;
                int fx = sx & 255, fy = sy & 255;
                uint top = fx == 0 ? source[a] : Blend(source[a], source[a + 1], fx);
                if (fy == 0) result[i] = top;
                else
                {
                    int b = a + Width;
                    uint bottom = fx == 0 ? source[b] : Blend(source[b], source[b + 1], fx);
                    result[i] = Blend(top, bottom, fy);
                }
            }
        }
        private static readonly Int32Rect DynamicArea = new Int32Rect(0, 380, 902, 804);
        public WriteableBitmap Render(WriteableBitmap target, PortraitPose pose, double openness)
        {
            int frame = (int)Math.Round(Math.Max(0, Math.Min(1, openness)) * 120);
            bool changed = !initialized || lastEye != frame || lastPose.Time != pose.Time ||
                lastPose.Outer != pose.Outer || lastPose.Fringe != pose.Fringe;
            if (changed)
            {
                if (lastEye != frame) eyes.Compose(plate, source, result, Width, frame);
                double focus = Smooth((openness - 0.83) / 0.16);
                Move(Joint.Outer, pose.Outer, -0.17 * pose.Outer);
                Move(Joint.Wisp, pose.Wisps, 0.22 * pose.Wisps);
                Move(Joint.Back, pose.Back, 0);
                Move(Joint.Side, pose.Side, -0.12 * pose.Side);
                Move(Joint.Fringe, pose.Fringe, 0.16 * pose.Fringe);
                Move(Joint.Right, pose.Right, 0);
                Move(Joint.Ear, 0.14 * pose.Ear, pose.Ear);
                Move(Joint.Pendant, pose.Tassel, 0);
                Move(Joint.Smile, 0, -4.6 * pose.Smile);
                Move(Joint.Iris, focus * pose.GazeX, focus * pose.GazeY);
                Skin();
                lastEye = frame;
                lastPose = pose;
                initialized = true;
            }
            if (target == null)
            {
                target = new WriteableBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32, null);
                target.WritePixels(new Int32Rect(0, 0, Width, Height), result, Width * 4, 0);
            }
            else if (changed)
                target.WritePixels(DynamicArea, result, Width * 4, 0, DynamicArea.Y);
            return target;
        }
    }
}
