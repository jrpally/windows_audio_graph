using System.Windows;
using System.Windows.Controls;

namespace AudioInspector;
internal static class PipelineEvidenceTests {
    public static void Run(){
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
        var host=Inspector.GraphView(panCanvas,new PipelineDiagram(panCanvas));
        host.Width=650;host.Height=500;
        host.Measure(new Size(650,500));host.Arrange(new Rect(0,0,650,500));host.UpdateLayout();
        var tools=(StackPanel)host.Children[0];
        var layer=(Grid)host.Children[1];
        var pan=tools.Children.OfType<System.Windows.Controls.Primitives.ToggleButton>().Single();
        var handle=layer.Children.OfType<System.Windows.Controls.Primitives.Thumb>().Single();
        var scroll=layer.Children.OfType<GraphViewport>().Single();
        pan.IsChecked=true;
        if(handle.Visibility!=Visibility.Visible)throw new Exception("Pan surface is inactive");
        handle.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0,0));
        handle.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(-60,-250));
        host.UpdateLayout();
        if(Math.Abs(scroll.VerticalOffset-250)>1 || Math.Abs(scroll.HorizontalOffset-60)>1)throw new Exception("Thumb gesture failed to move the viewport");
        handle.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(-60,-250,false));
        pan.IsChecked=false;
        if(handle.Visibility!=Visibility.Collapsed)throw new Exception("Pan surface blocks card inspection");
        var assignment=new Assignment("Render","SFX","Offload","Composite",19,"{test}","Sample APO",null,["Default","Raw"],"Loaded · audiodg PID 42 (DLL only)");
        snapshot.Effects["effect"]=assignment;
        snapshot.Add(new("effect","APO",assignment.Name,assignment.Runtime,"Fixture","Technical evidence"));
        var report=InspectorReport.Create(snapshot,"effect","",new Dictionary<string,Signal>());
        if(!report.Fields.Contains(new InspectorField("Audio path","Offload")) || !report.Checks.Any(f=>f.Label.Contains("Processing") && f.Value.Contains("Unknown")))
            throw new Exception("Effect inspector lost the offload path or overstated processing");
        var sessionPanel=new ChannelPanel(true);
        sessionPanel.Update(new Signal("Playback",0,6,0,0,"Session meter channels","",[0,0,0,0,0,0]));
        if(!sessionPanel.Children.OfType<TextBlock>().First().Text.Contains("stream format unavailable"))
            throw new Exception("Session metering count was presented as a stream format");
    }
}







