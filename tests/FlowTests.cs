using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
namespace AudioInspector;
internal static class FlowTests {
    public static int Run(){
        StartupTests.Run();
        PipelineEvidenceTests.Run();
        var surface=new Canvas();var diagram=new PipelineDiagram(surface);var s=new Snapshot();
        s.Add(new("device","Endpoint","Test output","Active","Test","fixture"));
        s.Add(new("session:test","Session","Test session","Active","Test","fixture"));
        s.Add(new("process","Process","Test process","Observed","Test","fixture"));
        s.Edges.Add(new("process","session:test","Session process"));s.Edges.Add(new("session:test","device","Endpoint association"));
        foreach(var node in s.Nodes.Values){
            var info=InspectorReport.Create(s,node.Id,"",new Dictionary<string,Signal>());
            if(info.Fields[0].Label!="What it does" || info.Fields[0].Value.Length<35)
                throw new Exception("Missing explanation for "+node.Kind);
        }
        diagram.Live(s,false,_=>{});
        surface.Measure(new Size(surface.Width,surface.Height));
        surface.Arrange(new Rect(0,0,surface.Width,surface.Height));
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)surface.Width,(int)surface.Height,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var link=surface.Children.OfType<Line>().Single(l=>l.Focusable && l.ToolTip?.ToString()=="EFX → Kernel streaming");
        var hit=System.Windows.Media.VisualTreeHelper.HitTest(surface,new Point(link.X1+4,link.Y2-40));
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
            foreach(var map in new[]{diagram.Diagram,other.Diagram}){
                var data=ExternalGraph.Capture(direction,map,s);
                var draw=System.Xml.Linq.XElement.Parse(data.DrawIo());
                var ml=System.Xml.Linq.XElement.Parse(data.GraphML());
                var ns=ml.Name.Namespace;
                var pages=draw.Elements("diagram").ToDictionary(p=>p.Attribute("id")!.Value);
                foreach(var box in map.Boxes){
                    var card=pages["overview"].Descendants("UserObject").Single(n=>n.Attribute("id")!.Value==box.Id);
                    var page=pages[card.Attribute("link")!.Value.Split(',')[1]];
                    if(!page.Descendants("UserObject").Any(n=>n.Attribute("link")?.Value=="data:page/id,overview")||
                        !card.Attribute("label")!.Value.Contains(box.Title)&&box.Width>0||
                        !ml.Descendants(ns+"node").Single(n=>n.Attribute("id")!.Value==box.Id).Value.Contains(box.Title))
                        throw new Exception("Missing graph label or link");
                }
                var expected=map.Connections().Select(e=>(e.From,e.To));
                if(draw.Elements("diagram").First().Descendants("mxCell").Count(c=>c.Attribute("vertex")!=null)!=map.Boxes.Count||
                    ml.Descendants(ns+"node").Count()!=map.Boxes.Count||
                    !expected.SequenceEqual(ml.Descendants(ns+"edge").Select(e=>(e.Attribute("source")!.Value,e.Attribute("target")!.Value)))||
                    !expected.SequenceEqual(draw.Descendants("mxCell").Where(c=>c.Attribute("edge")!=null).Select(e=>(e.Attribute("source")!.Value,e.Attribute("target")!.Value))))
                    throw new Exception("External graph structure changed");
            }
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
        var full=new Snapshot();
        full.Add(new("mic","Endpoint","Test microphone","Active","Test","fixture"));
        full.Directions["mic"]="Capture";
        full.Specifications["mic"]=new(){[Enhancements.Key]="1"};
        full.Add(new("out","Endpoint","Hidden output","Disabled","Test","fixture"));
        full.Directions["out"]="Render";
        full.Add(new("session:rec","Session","Inactive session","Inactive","Test","fixture"));
        full.Add(new("pid:42","Process","Recorder","Observed","Test","fixture"));
        full.Edges.Add(new("pid:42","session:rec","Owner"));
        full.Edges.Add(new("session:rec","mic","Endpoint association"));
        full.Effects["fx"]=new("mic","SFX","Offload","Classic",11,"test-id","Hidden effect","test.dll",["Default"],"Configured");
        string txt=GraphText.FullPipeline(full,new Dictionary<string,Signal>(),null,null,true,true);
        int start=txt.IndexOf("=== CAPTURE ===",StringComparison.Ordinal);
        int end=txt.IndexOf("=== RENDER / PLAYBACK ===",StringComparison.Ordinal);
        if(start<0||end<=start||!txt[start..end].Contains("session:rec")||!txt[start..end].Contains("Enhancements: Disabled")||
            !txt[start..end].Contains("Recorder")||!txt[end..].Contains("Hidden output")||!txt.Contains("Hidden effect")||
            !txt.Contains("Snapshot: Frozen")||txt.Contains("SYNTHETIC EXAMPLE"))
            throw new Exception("Incomplete capture-first pipeline");
        s.Offload["device"]="not supported by this endpoint";
        s.Add(new("session:idle","Session","Inactive session","Inactive","Test","fixture"));
        s.Edges.Add(new("session:idle","device","Endpoint association"));
        foreach(var node in s.Nodes.Values){
            var info=InspectorReport.Create(s,node.Id,"",new Dictionary<string,Signal>());
            if(info.Fields[0].Label!="What it does" || info.Fields[0].Value.Length<35)
                throw new Exception("Missing explanation for "+node.Kind);
        }
        diagram.Live(s,false,_=>{});
        if(diagram.Diagram.Boxes.Any(b=>b.Title=="Inactive session"))throw new Exception("Stale inactive card");
        diagram.Live(s,true,_=>{});
        signals["session:test"]=Sample("Playback",0.5);
        diagram.SignalFrame(signals);
        double stereoTop=diagram.Diagram.Boxes.First(b=>b.Title=="SFX").Y;
        if(stereoTop>375)throw new Exception("Excessive stereo spacing");
        signals["session:test"]=new("Playback",0.5,6,0,0,"Session","",[0.1,0.2,0.3,0.4,0.5,0.6]);
        signals["device"]=Sample("Playback",0.2);
        diagram.SignalFrame(signals);
        if(diagram.Diagram.Boxes.First(b=>b.Title=="SFX").Y<stereoTop+65)throw new Exception("Surround meters did not expand");
        if(!surface.Children.OfType<TextBlock>().Any(t=>t.Text=="6 → 2 ch, stage unknown") ||
            diagram.Diagram.Boxes.Any(b=>b.Detail=="Offload") ||
            !diagram.Diagram.Boxes.Any(b=>b.Detail.Contains("no stream, no instance")) ||
            surface.Children.OfType<VendorPanel>().Count()!=1)throw new Exception("Stereo graph regression");
        if(string.Join(" ",ChannelPanel.SessionNames(6,0))!="FL FR FC LFE BL BR" ||
            string.Join(" ",ChannelPanel.SessionNames(6,0x60f))!="FL FR FC LFE SL SR")throw new Exception("Channel order regression");
        var sample=new VendorSample();
        sample.Matches["device"]=new(){"ExampleAudio"};
        if(!sample.Related("device","ExampleAudioService") || sample.Related("other","ExampleAudioService"))
            throw new Exception("Endpoint matching crossed devices");
        var history=new SectionHistory();
        history.Update(sample);
        history.Saved(sample);
        sample.Errors.Add("Access denied");
        history.Update(sample);
        sample.Errors.Clear();
        sample.Sections.AddRange(["ExampleAudio-State","ExampleAudio-Config"]);
        history.Update(sample);
        if(sample.Changes.Count!=2 ||
            sample.AddedSinceExport?.Count()!=2)throw new Exception("Section history regression");
        sample.Sections.Clear();
        history.Update(sample);
        if(sample.Changes.Count!=4 || sample.Changes[0].Action!="Disappeared")throw new Exception("Removal diff missing");
        s.Offload["device"]="supported";
        diagram.Live(s,false,_=>{});
        if(!diagram.Diagram.Boxes.Any(b=>b.Detail=="Offload"))throw new Exception("Supported branch missing");
        var json=SnapshotExport.Create(s,diagram,new PipelineDiagram(new Canvas{Width=1,Height=1}),signals);
        if(!json.Contains("OrderAssumed") || !json.Contains("PreviousSections"))throw new Exception("Missing diagnostics metadata");
        return 0;
    }
}
