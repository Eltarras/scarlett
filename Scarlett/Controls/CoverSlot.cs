using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Scarlett.Controls
{
    /// <summary>The place of an upright cover: as wide as it is given, and half as high again.</summary>
    public sealed partial class CoverSlot : Grid
    {
        protected override Size MeasureOverride(Size room)
        {
            double width = double.IsInfinity(room.Width) ? 124 : room.Width;
            var size = new Size(width, width * 1.5);
            base.MeasureOverride(size);
            return size;
        }
    }
}
