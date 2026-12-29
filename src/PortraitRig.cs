using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DragonLauncher
{
    // All joints are in the coordinates of the supplied 1254 x 1254 portrait.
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
        private const int Width = StarfallArt.Size, Height = StarfallArt.Size;
        private enum Joint { Outer, Wisp, Back, Side, Fringe, Right, Ear, Pendant, Smile, Iris, Loop, Shoulder, Count }
        private struct Sample
        {
            public int Index;
            public int Weight;
        }
        private const int Blocks = 18;
        private static readonly ParallelOptions Workers = new ParallelOptions {
            MaxDegreeOfParallelism = Math.Max(1, Math.Min(6, Environment.ProcessorCount / 2)) };
        private readonly Sample[][] maps = new Sample[(int)Joint.Count][];
        private readonly int[,] limits = new int[(int)Joint.Count, Blocks + 1];
        private readonly int[] starts = new int[Blocks + 1];
        private readonly Offset[] shifts = new Offset[(int)Joint.Count];
        private readonly Action<int> paintBlock;
        private readonly uint[] plate = new uint[Width * Height];
        private readonly uint[] source, result;
        private readonly EyeRig eyes;
        private int lastEye = -1;
        private PortraitPose lastPose;
        private bool initialized;

        // Skip transparent air, retaining a safety margin larger than every
        // animated excursion. Each tile covers 32px; two rings cover 64px.
        private const int Tiles = (Width + 31) / 32;
        private readonly bool[] occupied = new bool[Tiles * Tiles];

        private void FindCoverage()
        {
            for (int ty = 0; ty < Tiles; ty++)
                for (int tx = 0; tx < Tiles; tx++)
                {
                    bool filled = false;
                    for (int y = 32 * ty; y < Math.Min(32 * (ty + 1), Height) && !filled; y++)
                        for (int x = 32 * tx; x < Math.Min(32 * (tx + 1), Width); x++)
                            if (plate[y * Width + x] != 0) { filled = true; break; }
                    if (!filled) continue;
                    for (int row = Math.Max(0, ty - 2); row <= Math.Min(Tiles - 1, ty + 2); row++)
                        for (int col = Math.Max(0, tx - 2); col <= Math.Min(Tiles - 1, tx + 2); col++)
                            occupied[row * Tiles + col] = true;
                }
        }

        public PortraitRig(BitmapSource open, EyeRig rig)
        {
            eyes = rig;
            new FormatConvertedBitmap(open, PixelFormats.Pbgra32, null, 0).CopyPixels(plate, Width * 4, 0);
            FindCoverage();
            source = (uint[])plate.Clone();
            result = (uint[])plate.Clone();
            // The loop, leading lock and two trailing curls have different
            // roots. Keep their weights clear of the horn, ear and clothing.
            Bind(Joint.Loop, 328, 174, 566, 481, (x, y) =>
                Band(y, 174, 290, 421, 481) * Band(x, 328, 377, 425, 566));
            Bind(Joint.Outer, 61, 330, 642, 660, (x, y) =>
                Band(y, 330, 529, 615, 660) * Band(x, 61, 136, 266, 642)
                * Smooth((453 + 0.37 * (612 - y) - x) / 103));
            Bind(Joint.Wisp, 60, 568, 493, 1039, (x, y) =>
                Band(y, 568, 721, 886, 1039) * Band(x, 60, 125, 265, 493)
                * (1 - Band(y, 603, 648, 686, 754) * Smooth((x - 370) / 89)));
            Bind(Joint.Back, 1, 847, 666, 1253, (x, y) =>
                Band(y, 847, 1002, 1140, 1253) * Band(x, 1, 66, 251, 666)
                * Smooth((482 - x + Math.Max(0, 1089 - y) * 1.12) / 92));
            Bind(Joint.Side, 644, 242, 1082, 1025, (x, y) => {
                double center = 752 + Math.Max(0, y - 508) * 0.43;
                double protectEye = 1 - Band(y, 453, 517, 611, 674) * Smooth((x - 742) / 58);
                double protectEar = 1 - Band(y, 551, 610, 805, 875) * Smooth((868 - x) / 95);
                return Band(y, 242, 551, 745, 1025) * Smooth((124 - Math.Abs(x - center)) / 80)
                    * protectEye * protectEar * Band(x, 644, 711, 913, 1068);
            });
            Bind(Joint.Fringe, 821, 144, 1249, 672, (x, y) => {
                double right = Smooth((x - 978 - (y - 354) * 0.42) / 84);
                double protect = 1 - Band(y, 429, 512, 616, 661) * Smooth((1148 - x) / 54);
                return Band(y, 144, 436, 506, 672) * Band(x, 821, 933, 1161, 1248)
                    * (0.6 + 0.4 * right) * protect;
            });
            Bind(Joint.Right, 701, 684, 1130, 1253, (x, y) => {
                double center = 804 + (y - 684) * 0.36;
                return Band(y, 684, 879, 1134, 1253) * Smooth((110 - Math.Abs(x - center)) / 67)
                    * Smooth((x - 779) / 37) * Smooth((1109 - x) / 56);
            });
            Bind(Joint.Ear, 416, 571, 761, 762, (x, y) =>
                Band(y, 571, 645, 700, 762) * Band(x, 416, 465, 499, 761));
            Bind(Joint.Pendant, 697, 732, 820, 877, (x, y) =>
                Band(x, 697, 730, 786, 820) * Band(y, 732, 795, 840, 877));
            Bind(Joint.Smile, 1085, 741, 1239, 868, (x, y) =>
                Smooth(1 - Math.Abs(y - 804) / 57) * Smooth(1 - Math.Abs(x - 1158) / 71));
            Bind(Joint.Iris, 907, 527, 1104, 620, (x, y) => {
                double dx = x - 1014, dy = y - 569 + dx * 0.089;
                return Smooth((94 - Math.Abs(dx)) / 32) *
                    Band(dy, -28 + dx * dx * 0.003, -13 + dx * dx * 0.003,
                        20 - dx * dx * 0.003, 37 - dx * dx * 0.003);
            });
            Bind(Joint.Shoulder, 398, 998, 983, 1253, (x, y) =>
                Band(x, 398, 544, 812, 983) * Band(y, 998, 1088, 1196, 1253));
            moving = MovingPixels();
            paintBlock = Skin;
            // Divide by active samples, not rows. Every worker owns a
            // contiguous, disjoint destination and only reads from source.
            for (int b = 0; b <= Blocks; b++)
            {
                int first = starts[b] = moving.Length * b / Blocks;
                int i = first == moving.Length ? Width * Height : moving[first];
                for (int joint = 0; joint < (int)Joint.Count; joint++)
                {
                    int start = b == 0 ? 0 : limits[joint, b - 1];
                    while (start < maps[joint].Length && maps[joint][start].Index < i) start++;
                    limits[joint, b] = start;
                }
            }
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
                    if (!occupied[(y >> 5) * Tiles + (x >> 5)]) continue;
                    int w = (int)Math.Round(256 * weight(x, y));
                    if (w > 0) samples.Add(new Sample { Index = y * Width + x, Weight = w });
                }
            maps[(int)joint] = samples.ToArray();
        }
        // The mutable composition state is plain managed data. Prepare it on
        // the worker, then transfer sole ownership to the UI dispatcher.
        private struct Offset { public int X, Y; }
        private readonly Offset[] offsets = new Offset[Width * Height];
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
            shifts[(int)joint].X = (int)Math.Round(-x * 256);
            shifts[(int)joint].Y = (int)Math.Round(-y * 256);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint Blend(uint a, uint b, int f)
        {
            // Pairs of pre-multiplied colour channels, 8-bit linear weights.
            const uint mask = 0x00ff00ff;
            uint w = (uint)f, k = 256 - w;
            uint rb = (a & mask) * k + (b & mask) * w + 0x00800080;
            uint ag = ((a >> 8) & mask) * k + ((b >> 8) & mask) * w + 0x00800080;
            return ((rb >> 8) & mask) | (ag & 0xff00ff00);
        }
        private void Skin(int block)
        {
            for (int joint = 0; joint < (int)Joint.Count; joint++)
            {
                int dx = shifts[joint].X, dy = shifts[joint].Y;
                if (dx == 0 && dy == 0) continue;
                Sample[] map = maps[joint];
                int limit = limits[joint, block + 1];
                for (int j = limits[joint, block]; j < limit; j++)
                {
                    int pixel = map[j].Index;
                    offsets[pixel].X += dx * map[j].Weight;
                    offsets[pixel].Y += dy * map[j].Weight;
                }
            }
            int end = starts[block + 1];
            for (int m = starts[block]; m < end; m++)
            {
                int i = moving[m];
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
        private static readonly Int32Rect DynamicArea = new Int32Rect(0, 144, Width, Height - 144);
        public WriteableBitmap Render(WriteableBitmap target, PortraitPose pose, double openness)
        {
            int frame = (int)Math.Round(Math.Max(0, Math.Min(1, openness)) * 120);
            bool changed = !initialized || lastEye != frame || lastPose.Time != pose.Time ||
                lastPose.Outer != pose.Outer || lastPose.Fringe != pose.Fringe;
            if (changed)
            {
                if (lastEye != frame) eyes.Compose(plate, source, result, frame);
                double focus = Smooth((openness - 0.83) / 0.16);
                Move(Joint.Loop, 1.08 * pose.Side, -0.8 * pose.Outer);
                Move(Joint.Outer, 1.72 * pose.Outer, -0.78 * pose.Outer);
                Move(Joint.Wisp, 2.28 * pose.Wisps, -0.35 * pose.Back);
                Move(Joint.Back, 1.78 * pose.Back, 0.5 * pose.Wisps);
                Move(Joint.Side, 1.68 * pose.Side, -0.39 * pose.Side);
                Move(Joint.Fringe, 2.18 * pose.Fringe, 0.5 * pose.Fringe);
                Move(Joint.Right, 2.52 * pose.Right, -0.18 * pose.Back);
                Move(Joint.Ear, 0.26 * pose.Ear, 2.14 * pose.Ear);
                Move(Joint.Pendant, 2.58 * pose.Tassel, -0.04 * pose.Tassel * pose.Tassel);
                Move(Joint.Smile, -1.4 * pose.Smile, -7.6 * pose.Smile);
                Move(Joint.Iris, 1.94 * focus * pose.GazeX, 1.86 * focus * pose.GazeY);
                Move(Joint.Shoulder, 0, 1.65 * pose.Y);
                Parallel.For(0, Blocks, Workers, paintBlock);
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
