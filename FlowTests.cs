using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
namespace AudioInspector;
internal static class FlowTests {
    public static int Run(){
        var surface=new Canvas();var diagram=new PipelineDiagram(surface);var s=new Snapshot();
        s.Add(new("device","Endpoint","Test output","Active","Test","fixture"));
        s.Add(new("session","Session","Test session","Active","Test","fixture"));
        s.Add(new("process","Process","Test process","Observed","Test","fixture"));
        s.Edges.Add(new("process","session","Session process"));s.Edges.Add(new("session","device","Endpoint association"));
        diagram.Live(s,false,_=>{});
        var signals=new Dictionary<string,Signal>();
        Signal Sample(string direction,double peak)=>new(direction,peak,2,3,48000,"Test","",[]);
        foreach(var direction in new[]{"Playback","Capture"}){
            signals["session"]=signals["device"]=Sample(direction,0.2);
            diagram.SignalFrame(signals);
            var active=surface.Children.OfType<Polyline>().Where(p=>p.HasAnimatedProperties).ToArray();
            if(active.Length!=3 || !active.Any(p=>p.Points.First().Y<241 && p.Points.Last().Y>=748))
                throw new InvalidOperationException("Incomplete animated route");
            diagram.Pause();
            if(active.Any(p=>p.HasAnimatedProperties))throw new InvalidOperationException("Freeze failed");
            signals["session"]=Sample(direction,0);
            diagram.SignalFrame(signals);
            if(active.Count(p=>p.Visibility==Visibility.Visible)!=1)throw new InvalidOperationException("Endpoint activity leaked into silent session");
            signals.Clear();diagram.SignalFrame(signals);
            if(active.Any(p=>p.Visibility==Visibility.Visible))throw new InvalidOperationException("Stale animation");
        }
        return 0;
    }
}
