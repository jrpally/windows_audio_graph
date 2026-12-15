using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace AudioInspector;

internal static class GraphImage {
    internal static void WritePng(Canvas graph,ScrollViewer scroll,bool full,Stream destination)=>
        WritePngAsync(graph,scroll,full,destination,CancellationToken.None,false).GetAwaiter().GetResult();

    internal static Task WritePngAsync(Canvas graph, ScrollViewer scroll, bool full,Stream destination,CancellationToken token,bool background=true){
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
        if(width<1||height<1)throw new InvalidOperationException("The graph has no visible area. Open the graph and wait for layout.");
        area=graph.TransformToVisual((Visual)VisualTreeHelper.GetParent(graph)).TransformBounds(area);
        double sx=area.Width/output.Width/dpi.DpiScaleX, sy=area.Height/output.Height/dpi.DpiScaleY;
        // Bound working memory only. Extremely wide rows go straight to the compressor in fragments.
        const int tile=2048, budget=4*1024*1024;
        int band=Math.Min(1024,Math.Max(1,budget/width));
        int stride=4*Math.Min(width,budget);
        var buffer=new byte[stride*band];
        var target=new RenderTargetBitmap(Math.Min(tile,width),Math.Min(band,height),96,96,PixelFormats.Pbgra32);
        var brush=new VisualBrush(graph){AutoLayoutContent=false,ViewboxUnits=BrushMappingMode.Absolute,Stretch=Stretch.Fill};
        var dispatcher=graph.Dispatcher;
        void Encode(){
        using var chunks=new PngChunks(destination);
        chunks.Encode(width,height,dpi.PixelsPerInchX,dpi.PixelsPerInchY,z=>{
            for(int y=0;y<height;){
                int h=Math.Min(band,height-y);
                for(int x=0;x<width;){
                    int w=Math.Min(tile,width-x);
                    token.ThrowIfCancellationRequested();
                    void RenderTile(){
                    brush.Viewbox=new Rect(area.X+x*sx,area.Y+y*sy,w*sx,h*sy);
                    var drawing=new DrawingVisual();
                    using(var dc=drawing.RenderOpen()){
                        var rect=new Rect(0,0,w,h);
                        dc.DrawRectangle(Brushes.Black,null,rect);
                        dc.DrawRectangle(brush,null,rect);
                    }
                    target.Render(drawing);
                    target.CopyPixels(new Int32Rect(0,0,w,h),buffer,stride,band==1?0:x*4);
                    }
                    if(background){
                        try{dispatcher.Invoke(RenderTile,System.Windows.Threading.DispatcherPriority.Background,token);}
                        catch(OperationCanceledException) when(token.IsCancellationRequested){
                            // WPF cancels the queued operation using its own token.
                            throw new OperationCanceledException(token);
                        }
                    }else RenderTile();
                    if(band==1)WriteRow(z,buffer.AsSpan(0,w*4),x==0);
                    x+=w;
                }
                if(band>1)for(int i=0;i<h;i++)WriteRow(z,buffer.AsSpan(i*stride,stride),true);
                y+=h;
            }
        });
        }
        if(background)return Task.Run(Encode,token);
        Encode();
        return Task.CompletedTask;
    }

    static void WriteRow(Stream output,Span<byte> bytes,bool start){
        if(start)output.WriteByte(0); // No PNG filter. The black background makes all pixels opaque.
        for(int i=0;i<bytes.Length;i+=4)(bytes[i],bytes[i+2])=(bytes[i+2],bytes[i]);
        output.Write(bytes);
    }
    internal static void WriteJpeg(Stream png,Stream destination){
        png.Position=0;
        var source=BitmapFrame.Create(png,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
        if(source.PixelWidth>65535||source.PixelHeight>65535)
            throw new InvalidOperationException("JPEG dimensions exceed the format range. Choose PNG to keep the full resolution.");
        var encoder=new JpegBitmapEncoder{QualityLevel=90};
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(source,PixelFormats.Bgr24,null,0)));
        encoder.Save(destination);
    }

    internal static async Task Save(Canvas graph, ScrollViewer scroll, bool full){
        if(Window.GetWindow(scroll) is not Inspector owner||!owner.BeginImage())return;
        var token=owner.Lifetime;
        try{
            // Snapshot before the dialog starts its own dispatcher loop.
            string temporary=Path.GetTempFileName();
            try{
                using(var stream=File.Create(temporary))await WritePngAsync(graph,scroll,full,stream,token);
                token.ThrowIfCancellationRequested();
                var dialog = new SaveFileDialog{
                    FileName = $"AudioGraph-{(full ? "full" : "view")}-{DateTime.Now:yyyyMMdd-HHmmss}",
                    Filter = "PNG - lossless (*.png)|*.png|JPEG - quality 90 (*.jpg, *.jpeg)|*.jpg;*.jpeg",
                    AddExtension=true,FilterIndex=1
                };
                if(dialog.ShowDialog(owner)!=true)return;
                string path=dialog.FileName;
                await Task.Run(()=>{
                token.ThrowIfCancellationRequested();
                switch(Path.GetExtension(path).ToLowerInvariant()){
                    case ".png":
                        File.Move(temporary,path,true);
                        break;
                    case ".jpg":
                    case ".jpeg":
                        string staging=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                        try{
                            using(var input=File.OpenRead(temporary))
                            using(var output=File.Create(staging))WriteJpeg(input,output);
                            token.ThrowIfCancellationRequested();
                            File.Move(staging,path,true);
                        }finally{File.Delete(staging);}
                        break;
                    default:throw new InvalidOperationException("Choose a .png, .jpg or .jpeg file extension.");
                }
                },token);
            }finally{
                File.Delete(temporary);
            }
        }catch(Exception error){
            if(!token.IsCancellationRequested&&owner.IsVisible)
                MessageBox.Show(owner,error.Message,"Graph export failed",MessageBoxButton.OK,MessageBoxImage.Error);
        }finally{owner.EndImage();}
    }
}
