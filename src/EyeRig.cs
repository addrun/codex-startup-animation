using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DragonLauncher
{
    // Aligned eyelid poses retain the iris and foreground hair at their original size.
    public sealed class EyeRig
    {
        private const int Columns = 11, PatchWidth = 214, PatchHeight = 132;
        private readonly uint[] pixels;
        private readonly int atlasWidth;
        private readonly int[] feather = new int[PatchWidth * PatchHeight];

        public EyeRig(string root, bool preferDetailTextures = true)
        {
            string path = Scene.ResolveTexturePath(root, Path.Combine("assets", "dragon-eye-motion.png"), preferDetailTextures);
            if (!File.Exists(path)) throw new FileNotFoundException("缺少睁眼动画图集，请保留 assets/dragon-eye-motion.png。", path);
            var atlas = new BitmapImage(); atlas.BeginInit(); atlas.CacheOption = BitmapCacheOption.OnLoad;
            atlas.UriSource = new Uri(path); atlas.EndInit(); atlas.Freeze();
            atlasWidth = atlas.PixelWidth;
            if (atlasWidth != Columns * PatchWidth * 2 || atlas.PixelHeight != Columns * PatchHeight)
                throw new InvalidDataException("睁眼动画图集尺寸应为 4708 × 1452。");
            pixels = new uint[atlas.PixelWidth * atlas.PixelHeight];
            new FormatConvertedBitmap(atlas, PixelFormats.Pbgra32, null, 0).CopyPixels(pixels, atlasWidth * 4, 0);
            for (int y = 0; y < PatchHeight; y++)
                for (int x = 0; x < PatchWidth; x++)
                    feather[y * PatchWidth + x] = (int)Math.Round(256 *
                        Smooth(Math.Min(x, PatchWidth - 1 - x) / 10.0) * Smooth(Math.Min(y, PatchHeight - 1 - y) / 10.0));
        }
        private static double Smooth(double x) { x = Math.Max(0, Math.Min(1, x)); return x * x * (3 - 2 * x); }
        // Install eyelids into the undecorated key art before drawing the
        // moving forelocks. Always blend against the immutable plate, so a
        // blink cannot accumulate dark seams around the two atlas patches.
        internal void Compose(uint[] plate, uint[] source, uint[] result, int width, int frame)
        {
            for (int eye = 0; eye < 2; eye++)
            {
                int originX = frame % Columns * PatchWidth * 2 + eye * PatchWidth;
                int originY = frame / Columns * PatchHeight;
                int dest = eye == 0 ? 606 * width + 326 : 548 * width + 549;
                for (int y = 0; y < PatchHeight; y++)
                {
                    int atlas = (originY + y) * atlasWidth + originX;
                    int start = dest + y * width;
                    for (int x = 0; x < PatchWidth; x++)
                    {
                        int coverage = feather[y * PatchWidth + x];
                        uint pixel = pixels[atlas + x];
                        source[start + x] = coverage == 256 ? pixel :
                            PortraitRig.Blend(plate[start + x], pixel, coverage);
                    }
                    Array.Copy(source, start, result, start, PatchWidth);
                }
            }
        }
    }
}
