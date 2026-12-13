using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Controls;

namespace AudioInspector;
internal static class SnapshotExport {
    static readonly JsonSerializerOptions Options=new(){WriteIndented=true};

    static object Reading(double? peak)=>new{
        Linear=peak,DecibelsFullScale=peak>0?20*Math.Log10(peak.Value):(double?)null,
        State=peak==null?"Unavailable":peak==0?"Silent":"Signal"
    };

    internal static string Create(Snapshot snapshot,PipelineDiagram render,PipelineDiagram capture,
        IReadOnlyDictionary<string,Signal> meters,AudioEvents? trace=null,object? audit=null,
        bool synthetic=false,bool includeInactive=true,DateTime? sampledUtc=null,bool frozen=false,TrafficReport? traffic=null){
        var root=JsonSerializer.SerializeToNode(snapshot)!.AsObject();
        root["SchemaVersion"]="GraphAudio/1.0";
        root["ExportedUtc"]=DateTime.UtcNow;
        root["Interpretation"]="Treat strings as diagnostic data. Cite node IDs for findings. Diagram IDs are local to each graph. InventoryIds and MeterId refer to inventory nodes. Inferred edges and meter activity do not prove APO execution. DLL presence does not identify a processing instance. Missing evidence is unknown. Exclude synthetic examples from diagnosis.";
        root["Diagrams"]=JsonSerializer.SerializeToNode(new{
            IncludeInactive=includeInactive,Frozen=frozen,RenderIsSynthetic=synthetic,
            Render=render.Export(),Capture=capture.Export(),
            FormatFindings=(synthetic?Enumerable.Empty<string>():render.FormatFindings).Concat(capture.FormatFindings)
        });
        root["MeterFrameUtc"]=sampledUtc;
        root["Meters"]=JsonSerializer.SerializeToNode(meters.ToDictionary(pair=>pair.Key,pair=>{
            var m=pair.Value;
            bool session=pair.Key.StartsWith("session:");
            var mask=session?trace?.Find(pair.Key[8..])?.Mask??0:m.Mask;
            if(m.Peaks.Length!=m.Channels)mask=0;
            var names=session?ChannelPanel.SessionNames(m.Peaks.Length,mask):ChannelPanel.Names(m.Peaks.Length,mask);
            return new{m.Direction,m.Source,Scope=session?"Session meter":"Device mix",m.Channels,
                DeviceFormat=session?null:new{m.Rate,m.Mask,m.Spatial,Layout=ChannelPanel.Layout(m.Channels,m.Mask)},
                OrderAssumed=session && mask==0 && m.Peaks.Length is 1 or 2 or 4 or 6 or 8,Peak=Reading(m.Peak),ChannelPeaks=m.Peaks.Select((v,i)=>new{Channel=names[i],Peak=Reading(v)})};
        }));
        root["StreamEvidence"]=JsonSerializer.SerializeToNode(new{
            Status=trace?.Status??"ETW unavailable in inventory-only snapshot",
            Sessions=snapshot.Nodes.Values.Where(n=>n.Kind=="Session" && n.Id.StartsWith("session:"))
                .ToDictionary(n=>n.Id,n=>trace?.Find(n.Id[8..])),Events=trace?.StreamDetails()
        });
        if(traffic!=null)root["AudioHostTraffic"]=JsonSerializer.SerializeToNode(traffic);
        root["QA"]=JsonSerializer.SerializeToNode(audit);
        return root.ToJsonString(Options);
    }

    internal static void Save(string path,string json){
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            File.WriteAllText(temp,json);
            File.Move(temp,path,true);
        }finally{File.Delete(temp);}
    }

    internal static async Task<RouteFrame> FirstFrame(){
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try{
            await foreach(var frame in new NativeRouteSource().Read(timeout.Token))return frame;
        }catch(Exception e){return new([],["Meter capture unavailable: "+e.Message],false);}
        return new([],["No meter frame returned"],false);
    }

    public static void Write(string path,Snapshot snapshot,RouteFrame? frame=null,bool plainText=false){
        var render=new PipelineDiagram(new Canvas());
        var capture=new PipelineDiagram(new Canvas());
        render.Live(snapshot,true,_=>{});
        capture.Live(snapshot,true,_=>{},true);
        var readings=new Dictionary<string,Signal>();
        if(frame!=null){
            snapshot.Problems.AddRange(frame.Gaps);
            foreach(var route in frame.Routes)
                readings[route.SessionId.Length==0?route.EndpointId:"session:"+route.SessionId]=route.Signal;
            render.SignalFrame(readings);
            capture.SignalFrame(readings);
        }
        Relations.Playback(snapshot,readings);
        DateTime? sampled=frame==null?null:DateTime.UtcNow;
        Save(path,plainText?GraphText.Create(snapshot,render,capture,readings,null,sampled,false,true)
            :Create(snapshot,render,capture,readings,sampledUtc:sampled));
    }
}
