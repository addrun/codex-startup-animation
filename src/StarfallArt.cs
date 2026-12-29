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

        internal static void Register(BitmapSource face, BitmapSource shut, BitmapSource horn, bool detail,
            out BitmapSource openFrame, out BitmapSource closedFrame)
        {
            byte[] plate = Decode(face);
            PlaceHorn(plate, Decode(horn));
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
