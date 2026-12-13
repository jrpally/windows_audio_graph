using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;

namespace AudioInspector;

internal record TrafficRow(int HostPid,string Direction,string Peer,int PeerPid,string Protocol,long Count,DateTime LastUtc);
internal record TrafficReport(string Status,TrafficRow[] Rows,long Unresolved,long Dropped);

internal sealed class TrafficPairs {
    readonly record struct Half(int Pid,DateTime Time,bool Sender,bool Ambiguous);
    readonly Dictionary<(string Protocol,string Key),Half> pending=new();
    readonly Dictionary<(int From,int To,string Protocol),TrafficRow> rows=new();
    Dictionary<int,ProcessInfo> processes=new();
    long unresolved,dropped;
    static bool Host(ProcessInfo? p)=>p?.Name.Equals("audiodg.exe",StringComparison.OrdinalIgnoreCase)==true;
    internal void ClearPending()=>pending.Clear();
    internal void Update(VendorSample sample){
        var next=sample.Tree.ToDictionary(p=>p.Pid);
        bool Changed(int pid)=>!next.TryGetValue(pid,out var p)||!processes.TryGetValue(pid,out var old)||old.Name!=p.Name||old.StartUtc!=p.StartUtc;
        foreach(var key in rows.Keys.Where(k=>Changed(k.From)||Changed(k.To)).ToArray())rows.Remove(key);
        foreach(var key in pending.Where(p=>Changed(p.Value.Pid)).Select(p=>p.Key).ToArray())pending.Remove(key);
        processes=next;
        Expire(sample.TimeUtc);
    }
    void Expire(DateTime now){
        foreach(var key in pending.Where(p=>now-p.Value.Time>TimeSpan.FromSeconds(3)).Select(p=>p.Key).ToArray()){
            if(Host(processes.GetValueOrDefault(pending[key].Pid)))unresolved++;
            pending.Remove(key);
        }
    }
    internal void Observe(string protocol,string key,bool sender,int pid,DateTime time){
        if(!processes.TryGetValue(pid,out var proc)||pid<=0||proc.StartUtc>time)return;
        if(key.Length==0){if(Host(proc))unresolved++;return;}
        var id=(protocol,key);
        bool found=pending.Remove(id,out var other);
        if(!found||(time-other.Time).Duration()>TimeSpan.FromSeconds(2)){
            if(found&&Host(processes.GetValueOrDefault(other.Pid)))unresolved++;
            if(pending.Count>=32768){dropped+=pending.Count;pending.Clear();}
            pending[id]=new(pid,time,sender,false);
            return;
        }
        if(other.Sender==sender){pending[id]=new(pid,time,sender,true);return;}
        bool host=Host(proc);
        if(other.Ambiguous){if(host||Host(processes[other.Pid]))unresolved++;return;}
        if(pid==other.Pid||host==Host(processes[other.Pid]))return;
        if(sender?time>other.Time:time<other.Time){unresolved++;return;}
        var peer=host?processes[other.Pid]:proc;
        var route=(sender?pid:other.Pid,sender?other.Pid:pid,protocol);
        if(rows.Count>=512&&!rows.ContainsKey(route)){dropped++;return;}
        rows[route]=new(host?pid:other.Pid,host==sender?"Outbound →":"Inbound ←",peer.Name,peer.Pid,protocol,
            (rows.GetValueOrDefault(route)?.Count??0)+1,time>other.Time?time:other.Time);
    }
    internal TrafficReport Report(string status)=>new(status,rows.Values.OrderByDescending(r=>r.LastUtc).ToArray(),unresolved,dropped);
}

internal sealed class HostTraffic:IDisposable {
    readonly object gate=new();
    readonly List<TraceEventSession> sessions=[];
    readonly Dictionary<string,string> states=new();
    TrafficPairs? pairs;
    bool paused;
    internal void Update(VendorSample v){lock(gate)pairs?.Update(v);}
    internal void Pause(bool value){lock(gate){paused=value;pairs?.ClearPending();}}
    internal TrafficReport? Report(){
        lock(gate)return pairs?.Report(string.Join("   ·   ",states.Select(p=>p.Key+" "+p.Value))+(paused?" · paused":""));
    }
    internal void Start(VendorSample? sample){
        Dispose();
        var run=new TrafficPairs();
        lock(gate){pairs=run;if(sample!=null)run.Update(sample);}
        void Observe(string protocol,string key,bool sender,TraceEvent e){
            lock(gate)if(pairs==run&&!paused)run.Observe(protocol,key,sender,e.ProcessID,e.TimeStamp.ToUniversalTime());
        }
        void StartSession(string kind,Action<TraceEventSession> configure){
            var session=new TraceEventSession("GraphAudio-"+kind+"-"+Guid.NewGuid().ToString("N"),TraceEventSessionOptions.NoRestartOnCreate);
            try{
                configure(session);
                var source=session.Source;
                lock(gate){sessions.Add(session);states[kind]="listening";}
                _=Task.Run(()=>{
                    try{source.Process();lock(gate)if(run==pairs)states[kind]="stopped";}
                    catch(Exception e){lock(gate)if(run==pairs)states[kind]="unavailable · "+e.Message;}
                });
            }catch(Exception e){
                session.Dispose();
                lock(gate)states[kind]="unavailable · "+e.Message;
            }
        }
        StartSession("ALPC",s=>{
            s.EnableKernelProvider(KernelTraceEventParser.Keywords.AdvancedLocalProcedureCalls);
            s.Source.Kernel.ALPCSendMessage+=e=>Observe("ALPC",e.MessageID==0?"":e.MessageID.ToString(),true,e);
            s.Source.Kernel.ALPCReceiveMessage+=e=>Observe("ALPC",e.MessageID==0?"":e.MessageID.ToString(),false,e);
        });
        StartSession("RPC",s=>{
            s.Source.Dynamic.All+=e=>{
                if((int)e.ID is not (5 or 6)||e.ProviderName!="Microsoft-Windows-RPC")return;
                string Field(string name){
                    int i=Array.FindIndex(e.PayloadNames,p=>p.Equals(name,StringComparison.OrdinalIgnoreCase));
                    return i<0?"":e.PayloadValue(i)?.ToString()??"";
                }
                string iid=Field("InterfaceUuid"),op=Field("ProcNum");
                var key=e.ActivityID==Guid.Empty||iid.Length==0||op.Length==0?"":$"{e.ActivityID}/{iid}/{op}";
                Observe("RPC",key,(int)e.ID==5,e);
            };
            s.EnableProvider("Microsoft-Windows-RPC",TraceEventLevel.Verbose);
        });
    }
    public void Dispose(){
        TraceEventSession[] old;
        lock(gate){pairs=null;old=sessions.ToArray();sessions.Clear();states.Clear();}
        foreach(var session in old){
            try{session.Dispose();}
            catch(Exception e){System.Diagnostics.Trace.TraceError("Traffic trace cleanup failed: "+e.Message);}
        }
    }
}
