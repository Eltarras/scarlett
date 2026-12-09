using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// A tile for something with no art of its own: its icon, centred on a dark background. The icon's picture is
    /// found first (<see cref="IconTileMath.Picture"/>), so an icon that comes with empty space around it is as large
    /// on the tile as one that fills its square.
    /// </summary>
    internal static class IconTile
    {
        /// <summary>Draw the tile and save it as a PNG. <paramref name="background"/>: a wide page background, with a smaller icon.</summary>
        internal static async Task DrawAsync(IRandomAccessStream icon, int width, int height, bool background, string file)
        {
            var decoder = await BitmapDecoder.CreateAsync(icon);
            int sourceWidth = (int)decoder.PixelWidth, sourceHeight = (int)decoder.PixelHeight;
            var whole = (await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
            var fit = IconTileMath.Fit(sourceWidth, sourceHeight, IconTileMath.Picture(whole, sourceWidth, sourceHeight),
                IconTileMath.Box(width, height, background));
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                new BitmapTransform
                {
                    ScaledWidth = (uint)fit.ScaledWidth,
                    ScaledHeight = (uint)fit.ScaledHeight,
                    Bounds = new BitmapBounds { X = (uint)fit.X, Y = (uint)fit.Y, Width = (uint)fit.Width, Height = (uint)fit.Height },
                    InterpolationMode = BitmapInterpolationMode.Fant,
                },
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var px = data.DetachPixelData();
            int iw = fit.Width, ih = fit.Height;

            // The background, then the icon blended on top (premultiplied alpha).
            var canvas = new byte[width * height * 4];
            for (int i = 0; i < canvas.Length; i += 4)
            {
                canvas[i] = IconTileMath.Blue; canvas[i + 1] = IconTileMath.Green; canvas[i + 2] = IconTileMath.Red; canvas[i + 3] = 0xFF;
            }
            int ox = (width - iw) / 2, oy = (height - ih) / 2;
            for (int y = 0; y < ih; y++)
                for (int x = 0; x < iw; x++)
                {
                    int s = (y * iw + x) * 4, d = ((oy + y) * width + ox + x) * 4;
                    int a = px[s + 3];
                    for (int c = 0; c < 3; c++) canvas[d + c] = (byte)Math.Min(255, px[s + c] + canvas[d + c] * (255 - a) / 255);
                }

            var tmp = file + ".tmp";
            using (var output = new InMemoryRandomAccessStream())
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)width, (uint)height, 96, 96, canvas);
                await encoder.FlushAsync();
                output.Seek(0);
                await using var fs = File.Create(tmp);
                await output.AsStreamForRead().CopyToAsync(fs);
            }
            File.Move(tmp, file, overwrite: true);
        }

        /// <summary>An icon from the shell (<see cref="ShellIcon"/>) as a picture <see cref="DrawAsync"/> can read.</summary>
        internal static async Task<IRandomAccessStream> AsStreamAsync(ShellIcon.Pixels icon)
        {
            var stream = new InMemoryRandomAccessStream();
            try
            {
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (uint)icon.Width, (uint)icon.Height, 96, 96, icon.Data);
                await encoder.FlushAsync();
                stream.Seek(0);
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
    }
}
