using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DragonLauncher
{
    // Registered 1:1 source cels, in portrait pixels. Use one shared base
    // for every expression. Only the local lid can differ between the cels.
    internal static class StarfallArt
    {
        internal const int Size = 1254;
        internal const double HornScale = 0.85;
        internal const double HornAnchor = 646.0;

        private static byte[] Decode(BitmapSource source)
        {
            if (source.PixelWidth != Size || source.PixelHeight != Size)
                throw new InvalidDataException("星落近景需要配套的 1254 × 1254 素材。");
            var bytes = new byte[Size * Size * 4];
            new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0).CopyPixels(bytes, Size * 4, 0);
            return bytes;
        }

        private static double S(double v)
        {
            v = Math.Max(0, Math.Min(1, v));
            return v * v * (3 - 2 * v);
        }

        internal static double HornX(double x)
        {
            return HornAnchor + (x - HornAnchor) * HornScale;
        }

        // Register the new paint on the original animation plate once, before
        // extracting contours or building motion maps. Keep its alpha, the
        // exact lash and iris pixels, and the transparent spaces between locks.
        private static void Paint(byte[] plate, byte[] cel, int i, int j, double amount)
        {
            amount *= S((cel[j + 3] - 200) / 46.0);
            if (amount <= 0 || plate[i + 3] == 0) return;
            for (int c = 0; c < 3; c++)
                plate[i + c] = (byte)Math.Round(plate[i + c] + (cel[j + c] - plate[i + c]) * amount);
        }

        private static void DressAndExpression(byte[] plate, byte[] dress)
        {
            // Stay on the cheek side of the curl and away from EyeRig.
            for (int y = 620; y < 865; y++)
            {
                double cheek = 1114 + 40 * S((736 - y) / 60.0);
                double feather = S((y - 620) / 27.0) * S((865 - y) / 32.0);
                // Keep both ends of the short nose shadow inside the crop
                // through the breathing cycle. Leave the smile registered 1:1.
                int nose = (int)Math.Round(12 * S((y - 642) / 27.0) * S((754 - y) / 32.0));
                for (int x = (int)cheek; x < Size; x++)
                {
                    int i = (y * Size + x) * 4;
                    int offset = Math.Min(nose, Size - 1 - x);
                    Paint(plate, dress, i, i + 4 * offset, feather * S((x - cheek) / 30));
                }
            }

            // Follow the back hair above the ruffles, dipping under the chin
            // at the right edge. Keep the outer moving locks on their old cel.
            for (int x = 319; x < Size; x++)
            {
                double top = 894 + 86 * S((x - 740) / 147.0)
                    - 40 * S((x - 950) / 109.0) + 40 * S((x - 1159) / 94.0);
                for (int y = (int)top; y < Size; y++)
                {
                    double left = Math.Max(319, 515 - 0.77 * (y - 900));
                    int i = (y * Size + x) * 4;
                    Paint(plate, dress, i, i, S((y - top) / 38.0) * S((x - left) / 40.0));
                }
            }
        }

        private static void PearlFinish(byte[] original, byte[] pearl)
        {
            // Use the existing silhouette and glint track. Register the top
            // bevel of the new painted cel inside the old outline, then
            // apply the shared 85% placement exactly once in PlaceHorn.
            for (int y = 0; y < 318; y++)
            {
                double left = 455 + 66 * S((y - 160) / 52.0) + 79 * S((y - 253) / 58.0);
                double right = 742 + 23 * S(y / 75.0) - 140 * S((y - 50) / 252.0);
                for (int x = (int)left; x < right; x++)
                {
                    int i = (y * Size + x) * 4;
                    int offset = (int)Math.Round(10 * S((62 - y) / 39.0) * S((614 - x) / 86.0));
                    double edge = S((x - left) / 11) * S((right - x) / 19) * S((318 - y) / 20.0);
                    Paint(original, pearl, i, i + 4 * offset, edge);
                }
            }
        }

        // The wardrobe drawing included a narrower replacement horn.
        // Use the original segmented horn at exactly 85% of both dimensions.
        // Blend the join in the hair, outside the horn's inked silhouette.
        private static void PlaceHorn(byte[] pixels, byte[] source)
        {
            for (int y = 0; y < 371; y++)
            {
                double v = (y + 0.5) / HornScale - 0.5;
                int iy = (int)v;
                double fy = v - iy;
                for (int x = 459; x < 818; x++)
                {
                    double edge = S((x - 459) / 36.0) * S((818 - x) / 72.0)
                        * S((371 - y) / 96.0);
                    // Protect the fine loop attached to the temple.
                    if (y > 129 && x < 548)
                        edge *= 1 - S((y - 129) / 47.0) * S((548 - x) / 31.0);
                    if (edge <= 0) continue;
                    double u = (x + 0.5 - HornAnchor) / HornScale + HornAnchor - 0.5;
                    int ix = (int)u;
                    double fx = u - ix;
                    int a = (iy * Size + ix) * 4, b = a + Size * 4;
                    int i = (y * Size + x) * 4;
                    double wa = (1 - fx) * (1 - fy) * source[a + 3] * edge;
                    double wb = fx * (1 - fy) * source[a + 7] * edge;
                    double wc = (1 - fx) * fy * source[b + 3] * edge;
                    double wd = fx * fy * source[b + 7] * edge;
                    double old = (1 - edge) * pixels[i + 3];
                    double alpha = wa + wb + wc + wd + old;
                    if (alpha > 0.01)
                        for (int c = 0; c < 3; c++)
                            pixels[i + c] = (byte)Math.Round((wa * source[a + c] + wb * source[a + 4 + c]
                                + wc * source[b + c] + wd * source[b + 4 + c] + old * pixels[i + c]) / alpha);
                    pixels[i + 3] = (byte)Math.Round(alpha);
                }
            }
        }

        private static BitmapSource Freeze(byte[] bytes)
        {
            var bitmap = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Bgra32, null, bytes, Size * 4);
            bitmap.Freeze();
            return bitmap;
        }

        // Suppress low-alpha matte noise. For detailed playback, limit a
        // small high-frequency boost to solid ink, never to the outer edge.
        private static void Finish(byte[] bytes, bool detail)
        {
            var raw = detail ? (byte[])bytes.Clone() : bytes;
            int stride = Size * 4;
            for (int i = 0; i < bytes.Length; i += 4)
            {
                int alpha = raw[i + 3];
                bytes[i + 3] = alpha >= 246 ? (byte)255 : (byte)(alpha < 19 ? 0 : alpha);
                if (!detail || alpha < 245 || i < stride || i >= bytes.Length - stride ||
                    i % stride == 0 || i % stride == stride - 4 ||
                    raw[i - 1] < 239 || raw[i + 7] < 239 || raw[i - stride + 3] < 239 || raw[i + stride + 3] < 239) continue;
                for (int c = i; c < i + 3; c++)
                {
                    int residual = raw[c] * 4 - raw[c - 4] - raw[c + 4] - raw[c - stride] - raw[c + stride];
                    int gain = Math.Min(10, Math.Max(-10, residual / 6));
                    bytes[c] = (byte)Math.Max(0, Math.Min(255, raw[c] + gain));
                }
            }
        }

        internal static BitmapSource Detail(BitmapSource image, bool detail)
        {
            var data = Decode(image);
            Finish(data, detail);
            return Freeze(data);
        }

        internal static void Register(BitmapSource face, BitmapSource shut, BitmapSource horn,
            BitmapSource dress, BitmapSource pearl, bool detail,
            out BitmapSource openFrame, out BitmapSource closedFrame)
        {
            byte[] plate = Decode(face);
            DressAndExpression(plate, Decode(dress));
            byte[] originalHorn = Decode(horn);
            PearlFinish(originalHorn, Decode(pearl));
            PlaceHorn(plate, originalHorn);
            Finish(plate, detail);
            openFrame = Freeze(plate);

            byte[] blink = Decode(shut);
            Finish(blink, detail);
            for (int y = EyeRig.Top; y < EyeRig.Bottom; y++)
                for (int x = EyeRig.Left; x < EyeRig.Right; x++)
                {
                    double a = EyeRig.Edge(x, y);
                    int start = (y * Size + x) * 4;
                    for (int i = start; i < start + 3; i++)
                        plate[i] = (byte)Math.Round(plate[i] + (blink[i] - plate[i]) * a);
                }
            closedFrame = Freeze(plate);
        }
    }
}
