using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace AudioInspector;

internal static class GraphImage {
    internal static BitmapSource Capture(Canvas graph, ScrollViewer scroll, bool full){
        scroll.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(graph);
        double zoom = graph.LayoutTransform.Value.M11;
        var area = full
            ? new Rect(graph.RenderSize)
            : new Rect(scroll.HorizontalOffset / zoom, scroll.VerticalOffset / zoom,
                       scroll.ViewportWidth / zoom, scroll.ViewportHeight / zoom);
        double scale = full ? 1 : zoom;
        var output = new Rect(0, 0, area.Width * scale, area.Height * scale);
        int width = checked((int)Math.Ceiling(output.Width * dpi.DpiScaleX));
        int height = checked((int)Math.Ceiling(output.Height * dpi.DpiScaleY));
        if(width < 1 || height < 1 || (long)width * height > 64000000)
            throw new InvalidOperationException("Image size is outside the supported range. Try exporting the current view.");

        var drawing = new DrawingVisual();
        using(var context = drawing.RenderOpen()){
            context.DrawRectangle(Brushes.Black, null, output);
            // VisualBrush includes the canvas layout transform and scroll displacement.
            area = graph.TransformToVisual((Visual)VisualTreeHelper.GetParent(graph)).TransformBounds(area);
            var brush = new VisualBrush(graph){
                AutoLayoutContent = false,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = area,
                Stretch = Stretch.Fill
            };
            context.DrawRectangle(brush, null, output);
        }
        var image = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        image.Render(drawing);
        image.Freeze();
        return image;
    }

    internal static void Save(Canvas graph, ScrollViewer scroll, bool full){
        var owner = Window.GetWindow(scroll);
        try{
            // Snapshot before the dialog starts its own dispatcher loop.
            var image = Capture(graph, scroll, full);
            var dialog = new SaveFileDialog{
                FileName = $"AudioGraph-{(full ? "full" : "view")}-{DateTime.Now:yyyyMMdd-HHmmss}.png",
                Filter = "PNG image (*.png)|*.png", DefaultExt = ".png"
            };
            if(dialog.ShowDialog(owner) != true)return;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            string temporary = dialog.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try{
                using(var stream = File.Create(temporary))encoder.Save(stream);
                File.Move(temporary, dialog.FileName, true);
            }finally{
                File.Delete(temporary);
            }
        }catch(Exception error){
            MessageBox.Show(owner, error.Message, "Graph export failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
