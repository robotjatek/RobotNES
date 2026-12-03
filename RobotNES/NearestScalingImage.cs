using System.Windows.Controls;
using System.Windows.Media;

namespace RobotNES
{
    internal class NearestScalingImage : Image
    {
        protected override void OnRender(DrawingContext dc)
        {
            VisualBitmapScalingMode = BitmapScalingMode.NearestNeighbor;
            base.OnRender(dc);
        }
    }
}
