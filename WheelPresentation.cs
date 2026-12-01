using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace SentinelViewer
{
    static class WheelPresentation
    {
        internal static void Add(Model3DGroup scene, System.Collections.Generic.IEnumerable<Vehicle.Piece> pieces)
        {
            // Keep directional contrast instead of clipping the whole wheel under a bright ambient light.
            scene.Children.Add(new AmbientLight(Color.FromRgb(85, 85, 85)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(215, 215, 215), new Vector3D(2, 3, -4)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(80, 88, 100), new Vector3D(-2, -3, -1)));
            foreach (var piece in pieces.OrderBy(item => item.Alpha ? 1 : 0))
            {
                var material = new MaterialGroup(); material.Children.Add(piece.Model.Material);
                if (!piece.Alpha)
                {
                    material.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(220, 225, 235)) { Opacity = 0.45 }, 8));
                    material.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(125, 132, 145)) { Opacity = 0.35 }, 42));
                }
                material.Freeze();
                var model = new GeometryModel3D(piece.Model.Geometry, material) { Transform = piece.Model.Transform, BackMaterial = piece.Model.BackMaterial }; model.Freeze(); scene.Children.Add(model);
            }
        }
    }
}
