using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using QRCoder;
using System;
using System.Threading.Tasks;

namespace Scarlett.Controls
{
    /// <summary>A link drawn as a QR code to open on a phone (a living-room checkout, the Discord invitation, Xbox sign-in).</summary>
    internal static class PhoneCode
    {
        public static async Task ShowAsync(Image image, Uri uri)
        {
            byte[] png = PngByteQRCodeHelper.GetQRCode(uri.AbsoluteUri, QRCodeGenerator.ECCLevel.M, 6);
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            using var writer = new Windows.Storage.Streams.DataWriter(stream);
            writer.WriteBytes(png);
            await writer.StoreAsync();
            writer.DetachStream();
            stream.Seek(0);
            var picture = new BitmapImage();
            await picture.SetSourceAsync(stream);
            image.Source = picture;
        }
    }
}
