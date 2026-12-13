using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace AudioInspector;
internal sealed record StreamFacts(string Stream,int Channels,uint Mask,int Rate,string Mode,string Share,string Codec,string Offload);
internal sealed class AudioEvents : IDisposable {
    static readonly Guid Provider=new("AE4BD3BE-F36F-45B6-8D21-BDD6FB832853");
    readonly Dictionary<string,Dictionary<string,StreamFacts>> observed=new(StringComparer.Ordinal);
    readonly object gate=new();
    TraceEventSession? session;
    public string Status {get;private set;}="ETW disabled";
    public string[] StreamDetails(){
        lock(gate)return observed.SelectMany(pair=>pair.Value.Values.Select(f=>$"{pair.Key}\nStream {f.Stream} · {f.Channels} channels · {(f.Rate>0?f.Rate+" Hz":"rate unknown")}\nMode {Display(f.Mode)} · sharing {Display(f.Share)} · offload {Display(f.Offload)} · source codec {Display(f.Codec)}")).Prepend(Status).ToArray();
    }
    static string Display(string v)=>v.Length==0?"unknown (field absent)":v;
    internal int ObservedCount(string instance){
        lock(gate)return observed.GetValueOrDefault(instance)?.Count??0;
    }
    public StreamFacts? Find(string instance){
        lock(gate)return observed.TryGetValue(instance,out var streams)&&streams.Count==1?streams.Values.First():null;
    }
    public void Start(){
        if(session!=null)return;
        try{
            var trace=new TraceEventSession("GraphAudio-"+Guid.NewGuid().ToString("N"));
            session=trace;
            trace.Source.Dynamic.All+=Observe;
            trace.EnableProvider(Provider,TraceEventLevel.Verbose);
            Status="ETW listening · no uniquely correlated stream creation for unknown fields";
            _=Task.Run(()=>{try{trace.Source.Process();}catch(Exception e){lock(gate)if(session==trace){Status="ETW unavailable · "+e.Message;observed.Clear();}}});
        }catch(Exception e){Dispose();Status="ETW unavailable · "+e.Message+" (elevation may be required)";}
    }
    void Observe(TraceEvent e){
        if(e.ProviderGuid!=Provider)return;
        string Field(params string[] names){
            foreach(var name in names){
                int index=Array.FindIndex(e.PayloadNames,p=>p.Equals(name,StringComparison.OrdinalIgnoreCase));
                if(index>=0)return e.PayloadValue(index)?.ToString()??"";
            }
            return "";
        }
        var instance=Field("SessionInstanceIdentifier","AudioSessionInstanceId");
        var stream=Field("StreamId","AudioStreamId");
        if(instance.Length==0||stream.Length==0)return;
        lock(gate){
            if(e.EventName.Contains("Destroy",StringComparison.OrdinalIgnoreCase)||e.EventName.Contains("Close",StringComparison.OrdinalIgnoreCase)){
                if(observed.TryGetValue(instance,out var old)){old.Remove(stream);if(old.Count==0)observed.Remove(instance);}
                return;
            }
            if(!e.EventName.Contains("Create",StringComparison.OrdinalIgnoreCase)&&!e.EventName.Contains("Initialize",StringComparison.OrdinalIgnoreCase))return;
            int.TryParse(Field("nChannels","ChannelCount"),out int channels);
            int.TryParse(Field("nSamplesPerSec","SampleRate"),out int rate);
            uint.TryParse(Field("dwChannelMask","ChannelMask"),out uint mask);
            var share=Field("ShareMode") switch{"0"=>"Shared","1"=>"Exclusive","Shared"=>"Shared","Exclusive"=>"Exclusive",_=>""};
            if(!observed.ContainsKey(instance)&&observed.Count>=1024)observed.Clear();
            if(!observed.TryGetValue(instance,out var states))observed[instance]=states=new();
            if(states.Count>=64&&!states.ContainsKey(stream))return;
            if(channels<0 || channels>256 || rate<0)return;
            states[stream]=new(stream,channels,mask,rate,EndpointEffects.Mode(Field("ProcessingMode","AudioProcessingMode")),share,Field("SourceCodec"),Field("IsOffload","Offload"));
        }
    }
    public void Dispose(){
        var old=session;session=null;old?.Dispose();
        lock(gate)observed.Clear();
        Status="ETW disabled";
    }
}

