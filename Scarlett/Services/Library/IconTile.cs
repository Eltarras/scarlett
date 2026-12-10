using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Scarlett.Services.Library
{
    /// <summary>
    /// A tile for something with no art of its own: its icon, centred on a dark background; or the icon alone on a clear
    /// square (<see cref="DrawBareAsync"/>). The icon's picture is found first (<see cref="IconTileMath.Picture"/>), so an
    /// icon that comes with empty space around it is as large as one that fills its square.
    /// </summary>
    internal static class IconTile
    {
        /// <summary>Draw the tile and save it as a PNG. <paramref name="background"/>: a wide page background, with a smaller icon.</summary>
        internal static Task DrawAsync(IRandomAccessStream icon, int width, int height, bool background, string file) =>
            RenderAsync(icon, width, height, IconTileMath.Box(width, height, background), opaque: true, file);

        /// <summary>
        /// The icon alone, for showing an app as its icon: its picture scaled to fill a clear square of
        /// <paramref name="size"/> pixels, saved as a PNG.
        /// </summary>
        internal static Task DrawBareAsync(IRandomAccessStream icon, int size, string file) =>
            RenderAsync(icon, size, size, size, opaque: false, file);

        /// <summary>
        /// The icon's picture, its longer side <paramref name="box"/> pixels, centred on a canvas of this size: on the
        /// tile's background when <paramref name="opaque"/>, otherwise on nothing.
        /// </summary>
        private static async Task RenderAsync(IRandomAccessStream icon, int width, int height, int box, bool opaque, string file)
        {
            var decoder = await BitmapDecoder.CreateAsync(icon);
            int sourceWidth = (int)decoder.PixelWidth, sourceHeight = (int)decoder.PixelHeight;
            var whole = (await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
            var fit = IconTileMath.Fit(sourceWidth, sourceHeight, IconTileMath.Picture(whole, sourceWidth, sourceHeight), box);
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

            // The background (or nothing), then the icon blended on top (premultiplied alpha, so alpha blends as a colour does).
            var canvas = new byte[width * height * 4];
            for (int i = 0; opaque && i < canvas.Length; i += 4)
            {
                canvas[i] = IconTileMath.Blue; canvas[i + 1] = IconTileMath.Green; canvas[i + 2] = IconTileMath.Red; canvas[i + 3] = 0xFF;
            }
            int ox = (width - iw) / 2, oy = (height - ih) / 2;
            for (int y = 0; y < ih; y++)
                for (int x = 0; x < iw; x++)
                {
                    int s = (y * iw + x) * 4, d = ((oy + y) * width + ox + x) * 4;
                    int a = px[s + 3];
                    for (int c = 0; c < 4; c++) canvas[d + c] = (byte)Math.Min(255, px[s + c] + canvas[d + c] * (255 - a) / 255);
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

        /// <summary>A picture (a Store app's logo from its package) as pixels, like the shell's icons: BGRA, straight alpha.</summary>
        internal static async Task<ShellIcon.Pixels> ReadPixelsAsync(IRandomAccessStream picture)
        {
            var decoder = await BitmapDecoder.CreateAsync(picture);
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            return new ShellIcon.Pixels(data.DetachPixelData(), (int)decoder.PixelWidth, (int)decoder.PixelHeight);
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
