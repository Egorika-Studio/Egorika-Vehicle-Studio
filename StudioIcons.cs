using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

namespace SentinelViewer
{
    static class StudioIcons
    {
        static readonly Dictionary<string, DrawingImage> cache = new Dictionary<string, DrawingImage>();
        internal static Image Image(string name, double size = 16) { return new Image { Source = Source(name, Color.FromRgb(221, 221, 221)), Width = size, Height = size, Stretch = Stretch.Uniform }; }

        internal static DrawingImage Source(string name, Color tint)
        {
            string key = name + tint; DrawingImage result;
            if (cache.TryGetValue(key, out result)) return result;
            if (name == "Database")
            {
                var databaseDrawing = new DrawingGroup(); var pen = new Pen(new SolidColorBrush(tint), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                databaseDrawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 20, 20))));
                databaseDrawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(10, 4.5), 7, 2.7)));
                databaseDrawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M3,4.5 L3,15.5 C3,19.1 17,19.1 17,15.5 L17,4.5")));
                databaseDrawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M3,10 C3,13.6 17,13.6 17,10")));
                databaseDrawing.Freeze(); result = new DrawingImage(databaseDrawing); result.Freeze(); cache[key] = result; return result;
            }
            string file = Path.Combine(StudioPaths.Root, "assets", "ui-icons", name + ".svg");
            XElement svg;
            using (var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit })) svg = XElement.Load(reader);
            var drawing = new DrawingGroup();
            // Keep the original 20-unit canvas rather than rescaling each glyph's ink bounds.
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 20, 20))));
            AddSvg(drawing, svg, tint, false);
            drawing.Freeze(); result = new DrawingImage(drawing); result.Freeze(); cache.Add(key, result); return result;
        }

        static double Number(XElement node, string attribute, double fallback = 0)
        {
            var value = (string)node.Attribute(attribute); return value == null ? fallback : Double.Parse(value, CultureInfo.InvariantCulture);
        }

        static void AddSvg(DrawingGroup parent, XElement node, Color tint, bool evenOdd)
        {
            string rule = (string)node.Attribute("fill-rule"); if (rule != null) evenOdd = rule == "evenodd";
            var group = new DrawingGroup { Opacity = Number(node, "opacity", 1) };
            if (node.Attribute("transform") != null) throw new InvalidDataException("Unsupported icon transform.");
            Geometry shape = null;
            switch (node.Name.LocalName)
            {
                case "svg": case "g": foreach (var child in node.Elements()) AddSvg(group, child, tint, evenOdd); break;
                case "path": shape = Geometry.Parse((evenOdd ? "F0 " : "F1 ") + (string)node.Attribute("d")); break;
                case "rect": shape = new RectangleGeometry(new Rect(Number(node, "x"), Number(node, "y"), Number(node, "width"), Number(node, "height")), Number(node, "rx"), Number(node, "ry", Number(node, "rx"))); break;
                case "circle": shape = new EllipseGeometry(new Point(Number(node, "cx"), Number(node, "cy")), Number(node, "r"), Number(node, "r")); break;
                default: throw new InvalidDataException("Unsupported icon element: " + node.Name.LocalName);
            }
            if (shape != null && (string)node.Attribute("fill") != "none") group.Children.Add(new GeometryDrawing(new SolidColorBrush(tint), null, shape));
            parent.Children.Add(group);
        }
    }
}
