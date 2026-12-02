using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RobotNES
{
    internal class NearestScalingImage : Image
    {
        // Parameterless ctor: required so this control can be declared in XAML and have its
        // Source set by a binding (the bitmap is a ViewModel property, not a ctor argument).
        public NearestScalingImage() : base()
        {
        }

        protected override void OnRender(DrawingContext dc)
        {
            VisualBitmapScalingMode = BitmapScalingMode.NearestNeighbor;
            base.OnRender(dc);
        }
    }
}
