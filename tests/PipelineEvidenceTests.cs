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
            graph.Live(snapshot,false,_=>{},capture);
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
        var sessionPanel=new ChannelPanel(true);
        sessionPanel.Update(new Signal("Playback",0,6,0,0,"Session meter channels","",[0,0,0,0,0,0]));
        if(!sessionPanel.Children.OfType<TextBlock>().First().Text.Contains("stream format unavailable"))
            throw new Exception("Session metering count was presented as a stream format");
    }
}


