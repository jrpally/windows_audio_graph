using System.Windows;
using System.Windows.Controls;

namespace AudioInspector;
internal static class PipelineEvidenceTests {
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr keys,IntPtr coordinates);

    public static void Run(){
        FeatureTests.Run();
        SessionTests.Run();

        for(int i=5;i<=12;i++){
            if(EndpointEffects.BaseSlot(i)!=i || EndpointEffects.BaseSlot(i+8)!=i)throw new Exception("Incorrect composite mode key");
        }
        var snapshot=new Snapshot();
        foreach(var flow in new[]{"Render","Capture"}){
            snapshot.Add(new(flow,"Endpoint",flow+" device","Active","Test","fixture"));
            snapshot.Directions[flow]=flow;
        }
        var canvas=new Canvas();var graph=new PipelineDiagram(canvas);
        foreach(bool capture in new[]{false,true}){
            string? nodeSelected=null;
            graph.Live(snapshot,false,id=>nodeSelected=id,capture);
            var titles=canvas.Children.OfType<Border>().Select(b=>(b.Child as StackPanel)?.Children.OfType<TextBlock>().FirstOrDefault()?.Text).ToArray();
            var boxes=canvas.Children.OfType<Border>().ToArray();
            string? detail=null;
            void Observe(string value)=>detail=value;
            graph.Explanation+=Observe;
            graph.ShowKernel(0);
            graph.Explanation-=Observe;
            if(detail==null || !detail.Contains("KS filters") || !detail.Contains((capture?"Capture":"Render")+" device"))
                throw new Exception("Kernel navigation lost its endpoint explanation");
            if(boxes.Any(b=>!b.Focusable))throw new Exception("Graph card cannot receive keyboard inspection");
            graph.Explanation+=Observe;
            foreach(var element in canvas.Children.OfType<FrameworkElement>().Where(c=>c.Focusable && c is not ScrollViewer)){
                nodeSelected=null;detail=null;
                element.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});
                if(nodeSelected==null && string.IsNullOrWhiteSpace(detail))throw new Exception("Mouse click produced no detail for "+element.GetType().Name);
            }
            graph.Explanation-=Observe;
            double StageTop(string prefix){
                var stage=boxes.Single(b=>b.Child is ScrollViewer {Content:StackPanel stack}
                    && stack.Children[0] is TextBlock heading && heading.Text.StartsWith(prefix) && heading.Text.EndsWith("Software"));
                return Canvas.GetTop(stage);
            }
            double CardTop(string name)=>Canvas.GetTop(boxes.Single(b=>b.Child is StackPanel stack && stack.Children[0] is TextBlock title && title.Text==name));
            double[] levels=[StageTop("SFX"),CardTop("Mix per processing mode"),StageTop("MFX"),CardTop("Mix"),StageTop("EFX")];
            if(capture)Array.Reverse(levels);
            if(levels.Zip(levels.Skip(1)).Any(pair=>pair.Second-pair.First<80))
                throw new Exception("Effect and mixer cards overlap or appear out of order");
            if(!titles.Contains((capture?"Capture":"Render")+" device") || titles.Contains((capture?"Render":"Capture")+" device"))
                throw new Exception("Capture and render inventories crossed");
        }
        var viewport=new GraphViewport(canvas){Width=680,Height=480};
        viewport.Measure(new Size(680,480));viewport.Arrange(new Rect(0,0,680,480));viewport.UpdateLayout();
        graph.Live(snapshot,false,_=>{});
        viewport.UpdateLayout();
        var target=canvas.Children.OfType<Border>().First(b=>b.Child is ScrollViewer);
        if(SystemParameters.WheelScrollLines!=0){
            for(int i=0;i<80;i++){
                var wheel=new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,-120){
                    RoutedEvent=System.Windows.Input.Mouse.PreviewMouseWheelEvent};
                target.RaiseEvent(wheel);
                viewport.UpdateLayout();
                if(!wheel.Handled)throw new Exception("Nested graph card consumed the wheel");
                if(viewport.VerticalOffset+viewport.ViewportHeight>1040)break;
            }
            if(viewport.VerticalOffset+viewport.ViewportHeight<=1040)throw new Exception("Wheel could not reach kernel row");
        }
        viewport.ScrollToTop();
        viewport.UpdateLayout();
        viewport.BeginPan(new Point(120,400));
        if(viewport.PanTo(new Point(120,400)))throw new Exception("Click was interpreted as a drag");
        if(!viewport.PanTo(new Point(120,100)))throw new Exception("Upward drag was ignored");
        viewport.UpdateLayout();
        if(Math.Abs(viewport.VerticalOffset-300)>1)throw new Exception("Dragging failed to scroll by the pointer distance");
        viewport.EndPan();
        if(viewport.PanTo(new Point(120,50)))throw new Exception("Graph continued dragging after release");
        var panCanvas=new Canvas{Width=1400,Height=1500};
        var liveDiagram=new PipelineDiagram(panCanvas);
        var host=Inspector.GraphView(panCanvas,liveDiagram,()=>{});
        host.Width=650;host.Height=500;
        host.Measure(new Size(650,500));host.Arrange(new Rect(0,0,650,500));host.UpdateLayout();
        var tools=(WrapPanel)host.Children[0];
        var layer=host.Children.OfType<Grid>().Single();
        var pan=tools.Children.OfType<System.Windows.Controls.Primitives.ToggleButton>().Single();
        var scroll=layer.Children.OfType<GraphViewport>().Single();
        if(scroll.ToolTip!=null || pan.ToolTip==null)throw new Exception("Keep navigation help off the graph.");
        foreach(FrameworkElement item in tools.Children)
            if(item.TranslatePoint(new Point(item.ActualWidth,item.ActualHeight),tools).X>tools.ActualWidth+1)
                throw new Exception("Graph toolbar clipped a control.");
        var window=new Window{Content=host,SizeToContent=SizeToContent.WidthAndHeight,ShowActivated=false,ShowInTaskbar=false};
        try{
            window.Show();
            window.UpdateLayout();
            var hwnd=new System.Windows.Interop.WindowInteropHelper(window).Handle;
            foreach(bool capture in new[]{false,true})
            foreach(bool grab in new[]{false,true}){
                liveDiagram.Live(snapshot,false,_=>{},capture);
                liveDiagram.SignalFrame(new Dictionary<string,Signal>{
                    [capture?"Capture":"Render"]=new Signal(capture?"Capture":"Playback",0.2,2,3,48000,"Test","",[0.1,0.2])
                });
                host.UpdateLayout();
                if(scroll.ScrollableHeight<=0)throw new Exception("Live meters disabled graph scrolling");
                host.UpdateLayout();
                pan.IsChecked=grab;
                scroll.ScrollToTop();
                host.UpdateLayout();
                var card=panCanvas.Children.OfType<Border>().First(b=>b.Tag is string tag && tag.Contains("|Software|MFX|"));
                scroll.ScrollToVerticalOffset(Canvas.GetTop(card)-230);
                scroll.ScrollToHorizontalOffset(Canvas.GetLeft(card));
                host.UpdateLayout();
                var screen=card.PointToScreen(new Point(40,40));
                var root=(System.Windows.Interop.HwndSource)PresentationSource.FromVisual(scroll);
                var client=root.CompositionTarget.TransformToDevice.Transform(((System.Windows.Media.Visual)root.RootVisual).PointFromScreen(screen));
                static IntPtr Pack(Point p)=>(IntPtr)(((int)p.Y<<16)|((int)p.X&65535));
                double beforeWheel=scroll.VerticalOffset;
                SendMessage(hwnd,0x20A,(IntPtr)(-120<<16),Pack(screen));
                host.UpdateLayout();
                if(SystemParameters.WheelScrollLines!=0 && scroll.VerticalOffset<=beforeWheel)throw new Exception("Window wheel input did not scroll");
                double start=scroll.VerticalOffset;
                client=root.CompositionTarget.TransformToDevice.Transform(((System.Windows.Media.Visual)root.RootVisual).PointFromScreen(card.PointToScreen(new Point(40,40))));
                string key=(string)card.Tag;
                var original=liveDiagram.Diagram.Connections().Select(e=>e.Start).ToArray();
                SendMessage(hwnd,0x201,(IntPtr)1,Pack(client));
                client.Y-=100;
                SendMessage(hwnd,0x200,(IntPtr)1,Pack(client));
                host.UpdateLayout();
                if(grab && scroll.VerticalOffset<=start)throw new Exception("Drag did not move while pressed");
                if(!grab && card.RenderTransform.Value.OffsetY>=0)throw new Exception("Card did not move");
                liveDiagram.Live(snapshot,false,_=>{},capture);
                liveDiagram.SignalFrame(new Dictionary<string,Signal>{
                    [capture?"Capture":"Render"]=new Signal(capture?"Capture":"Playback",0.2,2,3,48000,"Test","",[0.1,0.2])
                });
                host.UpdateLayout();
                if(scroll.ScrollableHeight<=0)throw new Exception("Live meters disabled graph scrolling");
                host.UpdateLayout();
                client.Y-=80;
                SendMessage(hwnd,0x200,(IntPtr)1,Pack(client));
                SendMessage(hwnd,0x202,IntPtr.Zero,Pack(client));
                host.UpdateLayout();
                if(!grab){
                    var moved=panCanvas.Children.OfType<Border>().Single(b=>Equals(b.Tag,key));
                    if(Math.Abs(moved.RenderTransform.Value.OffsetY+180*root.CompositionTarget.TransformFromDevice.M22)>1.5 ||
                        scroll.VerticalOffset!=start || original.SequenceEqual(liveDiagram.Diagram.Connections().Select(e=>e.Start)))
                        throw new Exception($"Block or connector lost after live refresh {capture} offset {moved.RenderTransform.Value.OffsetY} scroll {start} -> {scroll.VerticalOffset}");
                    liveDiagram.Blocks.Reset();
                    if(moved.RenderTransform.Value.OffsetY!=0)throw new Exception("Layout reset failed");
                    continue;
                }
                if(Math.Abs(scroll.VerticalOffset-start-180*root.CompositionTarget.TransformFromDevice.M22)>1.5)throw new Exception("Window mouse drag did not scroll in grab mode "+grab);
                if(scroll.IsMouseCaptured)throw new Exception("Mouse still captured after drag");
                SendMessage(hwnd,0x201,(IntPtr)1,Pack(client));
                client.Y+=180;
                SendMessage(hwnd,0x200,(IntPtr)1,Pack(client));
                SendMessage(hwnd,0x202,IntPtr.Zero,Pack(client));
                host.UpdateLayout();
                if(Math.Abs(scroll.VerticalOffset-start)>1.5)throw new Exception("Reverse drag failed");
            }
            using(var graphPng=new System.IO.MemoryStream())
            using(var graphJpg=new System.IO.MemoryStream()){
                GraphImage.WritePng(panCanvas,scroll,true,graphPng);
                GraphImage.WriteJpeg(graphPng,graphJpg);
                Console.WriteLine($"Graph PNG {graphPng.Length} bytes, JPG {graphJpg.Length} bytes");
                graphJpg.Position=0;
                var photo=System.Windows.Media.Imaging.BitmapFrame.Create(graphJpg);
                if(photo.PixelWidth!=Math.Ceiling(panCanvas.RenderSize.Width*System.Windows.Media.VisualTreeHelper.GetDpi(panCanvas).DpiScaleX))
                    throw new Exception("JPG resized graph");
            }
            panCanvas.Children.Clear();
            panCanvas.Background=System.Windows.Media.Brushes.Black;
            panCanvas.Width=1800;
            panCanvas.Height=1600;
            var marker=new Border{Width=120,Height=120,Background=System.Windows.Media.Brushes.Red};
            Canvas.SetLeft(marker,200);
            Canvas.SetTop(marker,600);
            panCanvas.Children.Add(marker);
            foreach(double scale in new[]{1.0,0.5}){
                panCanvas.LayoutTransform=new System.Windows.Media.ScaleTransform(scale,scale);
                host.UpdateLayout();
                scroll.ScrollToHorizontalOffset(200*scale);
                scroll.ScrollToVerticalOffset(600*scale);
                host.UpdateLayout();
                foreach(bool full in new[]{true,false}){
                    using var png=new System.IO.MemoryStream();
                    GraphImage.WritePng(panCanvas,scroll,full,png);
                    png.Position=0;
                    var decoded=System.Windows.Media.Imaging.BitmapFrame.Create(png);
                    var pixel=new byte[4];
                    int x=(int)((full?240:10)*decoded.DpiX/96);
                    int y=(int)((full?640:10)*decoded.DpiY/96);
                    decoded.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
                    using var jpg=new System.IO.MemoryStream();
                    GraphImage.WriteJpeg(png,jpg);
                    jpg.Position=0;
                    var jpeg=new System.Windows.Media.Imaging.JpegBitmapDecoder(jpg,System.Windows.Media.Imaging.BitmapCreateOptions.None,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
                    var rgb=new System.Windows.Media.Imaging.FormatConvertedBitmap(jpeg,System.Windows.Media.PixelFormats.Bgra32,null,0);
                    var sample=new byte[4];
                    rgb.CopyPixels(new Int32Rect(x,y,1,1),sample,4,0);
                    if(rgb.PixelWidth!=decoded.PixelWidth||rgb.PixelHeight!=decoded.PixelHeight||sample[2]<235||sample[0]>25)
                        throw new Exception("JPEG crop or color mismatch");
                    if(pixel[2]!=255)throw new Exception($"Missing PNG marker, full={full}, scale={scale}");
                }
            }
            panCanvas.Width=33000;
            panCanvas.Height=2000;
            Canvas.SetLeft(marker,32870);
            Canvas.SetTop(marker,1870);
            host.UpdateLayout();
            using var large=new System.IO.MemoryStream();
            GraphImage.WritePng(panCanvas,scroll,true,large);
            large.Position=0;
            var frame=System.Windows.Media.Imaging.BitmapFrame.Create(large);
            var dpi=System.Windows.Media.VisualTreeHelper.GetDpi(panCanvas);
            if(frame.PixelWidth!=Math.Ceiling(33000*dpi.DpiScaleX)||frame.PixelHeight!=Math.Ceiling(2000*dpi.DpiScaleY))
                throw new Exception("Large PNG was resized");
            var corner=new byte[4];
            frame.CopyPixels(new Int32Rect((int)(32920*dpi.DpiScaleX),(int)(1920*dpi.DpiScaleY),1,1),corner,4,0);
            if(corner[2]!=255||corner[0]!=0)throw new Exception("Large PNG lost far corner");
        }finally{window.Close();}
        DialogTests.Run();
        var assignment=new Assignment("Render","SFX","Offload","Composite",19,"{test}","Sample APO",null,["Default","Raw"],"Loaded · audiodg PID 42 (DLL only)");
        snapshot.Effects["effect"]=assignment;
        snapshot.Add(new("effect","APO",assignment.Name,assignment.Runtime,"Fixture","Technical evidence"));
        var report=InspectorReport.Create(snapshot,"effect","",new Dictionary<string,Signal>());
        if(!report.Summary.Any(f=>f.Value.Contains("PID 42")) ||
           !report.Summary.Any(f=>f.Label=="Processing" && f.Value.StartsWith("Unverified")) ||
           !report.CopyText().Contains("Technical evidence") || !report.CopyText().Contains("{test}"))
            throw new Exception("Evidence must explain host observations and preserve original identifiers");
        if(!report.Fields.First().Value.Contains("Stream effects"))throw new Exception("Missing APO explanation");
        if(!report.Fields.Contains(new InspectorField("Audio path","Offload")) || !report.Checks.Any(f=>f.Label.Contains("Processing") && f.Value.Contains("Unknown")))
            throw new Exception("Effect inspector lost the offload path or overstated processing");
        snapshot.Effects["effect"]=assignment with {Dll=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid()+".dll")};
        EffectAudit.Run(snapshot);
        if(!snapshot.Diagnostics.Any(f=>f.Rule=="APO-001"))throw new Exception("Missing library undetected");
        if(!EffectAudit.Expected(snapshot,"Capture","sample apo").Contains("Render device"))throw new Exception("Wrong endpoint undetected");
        if(!EffectAudit.Expected(snapshot,"Render","Sample APO").Contains("Offload"))throw new Exception("Offload assignment missing");
        var emptyCatalog=new Snapshot{Plugins=new(),HostDlls=new()};
        var populated=new Snapshot{Plugins=new(){["test"]=new("Studio effect","studio.dll","test","{id}")},HostDlls=new(){["studio.dll"]=42}};
        var additions=AuditHistory.Compare(emptyCatalog,populated).ToArray();
        if(additions.Length!=2 || !additions.Any(c=>c.Summary.Contains("registered") && c.Summary.Contains("Studio effect"))
            || !additions.Any(c=>c.Summary.Contains("studio.dll") && c.After.Contains("42")))
            throw new Exception("Missing registration or DLL event");
        if(AuditHistory.Compare(populated,emptyCatalog).Count()!=2 || AuditHistory.Compare(populated,new Snapshot()).Any()
            || AuditHistory.Compare(populated,populated).Any())throw new Exception("Invalid removal or duplicate event");
        var fixture=new Snapshot{FinishedUtc=DateTime.UtcNow};
        fixture.Directions["Render"]="Render";
        fixture.Add(snapshot.Nodes["Render"]);
        fixture.Add(snapshot.Nodes["effect"]);
        fixture.Effects["effect"]=assignment with{PathType="Software",Stage="EFX"};
        var changes=AuditHistory.Compare(new Snapshot(),fixture).Where(c=>c.Effect!=null).ToArray();
        var surface=new Canvas();
        var reactive=new PipelineDiagram(surface);
        reactive.Alerts.Update(new(),fixture,changes,"Capture");
        reactive.Live(fixture,false,_=>{},true);
        if(reactive.Alerts.Panel.IsVisible || reactive.Alerts.Panel.Visibility==Visibility.Visible)throw new Exception("Render alert leaked into capture");
        reactive.Alerts.Update(new(),fixture,changes,"Render");
        reactive.Live(fixture,false,_=>{});
        int Highlights()=>surface.Children.OfType<Border>().Count(b=>b.BorderBrush==System.Windows.Media.Brushes.Gold);
        if(Highlights()!=2 || reactive.Alerts.Panel.Visibility!=Visibility.Visible)throw new Exception("Expected effect and device highlights");
        fixture.FinishedUtc=fixture.FinishedUtc.AddSeconds(31);
        reactive.Alerts.Update(fixture,fixture,[],"Render");
        reactive.Live(fixture,false,_=>{});
        if(Highlights()!=0 || reactive.Alerts.Panel.Visibility!=Visibility.Collapsed)throw new Exception("Stale graph alert");
        reactive.Alerts.Update(emptyCatalog,populated,additions,"Render");
        reactive.Live(fixture,false,_=>{});
        if(Highlights()!=0 || reactive.Alerts.Panel.Visibility!=Visibility.Visible)throw new Exception("Unassigned plugin must only show a notice");
        if(!AuditHistory.Compare(new Snapshot(),snapshot).Any(c=>c.Component.Contains("Sample APO")))throw new Exception("Added effect missing");
        using var trace=new AudioEvents();
        var audit=new AuditView();
        audit.Update(snapshot,new(),trace);
        audit.Measure(new Size(1000,600));
        audit.Arrange(new Rect(0,0,1000,600));
        audit.Update(snapshot,new(),trace);
        if(DeviceProfile.Transition("Disabled","Active")!="Device enabled" ||
            DeviceProfile.Transition("Unplugged","Active")!="Device connected" ||
            DeviceProfile.Transition(null,"Active")!="Endpoint first seen")throw new Exception("Device state misclassified");
        var added=new Snapshot{FinishedUtc=DateTime.UtcNow};
        added.Add(new("new","Endpoint","Test headset","Active","Test","fixture"));
        added.Directions["new"]="Render";
        added.Specifications["new"]=new(){["Model ID"]="Model-42"};
        if(!DeviceProfile.Sku(added,"new").StartsWith("Unknown"))throw new Exception("Model treated as SKU");
        added.Specifications["new"]["System.Devices.Sku"]="SKU-123";
        added.Effects["fx"]=assignment with{Endpoint="new"};
        added.Add(new("fx","APO",assignment.Name,assignment.Runtime,"Fixture","Test"));
        EffectAudit.Run(added);
        audit.Register([new EndpointNotice("new","Endpoint added","",DateTime.UtcNow)]);
        audit.Update(added,new(),trace);
        audit.ShowTimeline();
        var events=System.Text.Json.JsonSerializer.Serialize(audit.Export());
        if(!events.Contains("SKU-123") || !events.Contains("Test headset") || !events.Contains("Sample APO") ||
           !events.Contains("Windows notification"))throw new Exception("Device history missing evidence");
        var sessionPanel=new ChannelPanel(true);
        sessionPanel.Update(new Signal("Playback",0,6,0,0,"Session meter channels","",[0,0,0,0,0,0]));
        if(!sessionPanel.Children.OfType<TextBlock>().First().Text.Contains("stream format unavailable"))
            throw new Exception("Session metering count was presented as a stream format");
    }
}
