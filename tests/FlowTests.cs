using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
namespace AudioInspector;
internal static class FlowTests {
    public static int Run(){
        PipelineEvidenceTests.Run();
        var surface=new Canvas();var diagram=new PipelineDiagram(surface);var s=new Snapshot();
        s.Add(new("device","Endpoint","Test output","Active","Test","fixture"));
        s.Add(new("session:test","Session","Test session","Active","Test","fixture"));
        s.Add(new("process","Process","Test process","Observed","Test","fixture"));
        s.Edges.Add(new("process","session:test","Session process"));s.Edges.Add(new("session:test","device","Endpoint association"));
        diagram.Live(s,false,_=>{});
        surface.Measure(new Size(surface.Width,surface.Height));
        surface.Arrange(new Rect(0,0,surface.Width,surface.Height));
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)surface.Width,(int)surface.Height,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var link=surface.Children.OfType<Line>().Single(l=>l.Focusable && l.ToolTip?.ToString()=="EFX → Kernel streaming");
        var hit=System.Windows.Media.VisualTreeHelper.HitTest(surface,new Point(link.X1+4,970));
        if(hit?.VisualHit!=link)throw new Exception($"Connector blocked by {hit?.VisualHit}");
        string? details=null;
        diagram.Explanation+=value=>details=value;
        link.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Left){RoutedEvent=UIElement.MouseLeftButtonUpEvent});
        if(details==null || !details.Contains("From: EFX") || !details.Contains("To: Kernel streaming") || !details.Contains("Inferred"))
            throw new Exception("Connector evidence missing");
        var signals=new Dictionary<string,Signal>();
        Signal Sample(string direction,double peak)=>new(direction,peak,2,3,48000,"Test","",[]);
        foreach(var direction in new[]{"Playback","Capture"}){
            signals["session:test"]=signals["device"]=Sample(direction,0.2);
            diagram.SignalFrame(signals);
            var other=new PipelineDiagram(new Canvas());
            other.Live(s,true,_=>{},true);
            var export=System.Text.Json.JsonDocument.Parse(SnapshotExport.Create(s,diagram,other,signals));
            var graph=export.RootElement.GetProperty("Diagrams").GetProperty("Render");
            if(graph.GetProperty("Edges").GetArrayLength()<9 || export.RootElement.GetProperty("Meters").GetProperty("session:test").GetProperty("Peak").GetProperty("Linear").GetDouble()!=0.2)
                throw new Exception("Incomplete diagnostic JSON");
            var report=GraphText.Create(s,diagram,other,signals,null,DateTime.UtcNow,false,true);
            if(!report.Contains("Session ID: session:test") || !report.Contains("Kernel streaming") ||
                !report.Contains("=== CAPTURE ===") || !report.Contains("dBFS") ||
                report.Count(c=>c=='\u2192')!=diagram.Diagram.Connections().Length+other.Diagram.Connections().Length)
                throw new Exception("Incomplete text graph");
            export.Dispose();
            var active=surface.Children.OfType<Polyline>().Where(p=>p.HasAnimatedProperties).ToArray();
            if(active.Length!=9 || active.Any(p=>Math.Abs(p.Points.First().Y-p.Points.Last().Y)>150))
                throw new InvalidOperationException("Incomplete animated route");
            diagram.Pause();
            if(active.Any(p=>p.HasAnimatedProperties))throw new InvalidOperationException("Freeze failed");
            signals["session:test"]=Sample(direction,0);
            diagram.SignalFrame(signals);
            if(active.Count(p=>p.Visibility==Visibility.Visible)!=6)throw new InvalidOperationException("Endpoint activity leaked into silent session");
            signals.Clear();diagram.SignalFrame(signals);
            if(active.Any(p=>p.Visibility==Visibility.Visible))throw new InvalidOperationException("Stale animation");
        }
        return 0;
    }
}


