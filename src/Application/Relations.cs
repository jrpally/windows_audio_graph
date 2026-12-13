using System.Runtime.InteropServices;
using System.Text;
namespace AudioInspector;

internal static class Relations {
    [DllImport("cfgmgr32",CharSet=CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node,string id,uint flags);
    [DllImport("cfgmgr32")] static extern int CM_Get_Parent(out uint parent,uint node,uint flags);
    [DllImport("cfgmgr32",CharSet=CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint node,StringBuilder id,int size,uint flags);
    static string Virtual(string id){
        if(CM_Locate_DevNodeW(out var node,@"SWD\MMDEVAPI\"+id,0)!=0||CM_Get_Parent(out var parent,node,0)!=0)
            return "Unknown · device parent unavailable";
        var text=new StringBuilder(512);
        if(CM_Get_Device_IDW(parent,text,text.Capacity,0)!=0)return "Unknown · enumerator unavailable";
        string value=text.ToString();
        return (value.Split('\\')[0].ToUpperInvariant() is "SWD" or "ROOT"?"Possibly virtual · software or root enumerator ":"Physical connector unknown · parent ")+value;
    }
    static void Add(Snapshot s,string code,string name,string text,string id=""){
        string device=s.Nodes.GetValueOrDefault(id)?.Name??"System";
        if(s.Diagnostics.Any(d=>d.Rule==code&&d.Id==id&&d.Evidence==text))return;
        s.Vendor.Relations.Add(new(id,code+" · "+text));
        s.Diagnostics.Add(new("Info",code,device,name,text,"Confirm the relationship with a controlled comparison.",id));
    }
    internal static void SinceExport(Snapshot s,Dictionary<string,string?>? paths){
        if(paths==null)return;
        foreach(var service in s.Vendor.Services)
            if(service.ImagePath!=null && paths.GetValueOrDefault(service.Name) is string old&&!old.Equals(service.ImagePath,StringComparison.OrdinalIgnoreCase))
                Add(s,"GEN-004",service.Name,$"{service.Name} changed image path since export. {old} → {service.ImagePath}");
    }
    internal static void Playback(Snapshot s,IReadOnlyDictionary<string,Signal> meters){
        var v=s.Vendor;
        var hosts=v.Tree.Where(p=>Profiles.Exe("audiodg",p.Name)).ToArray();
        bool complete=v.ProcessComplete&&hosts.Length>0&&hosts.All(p=>v.Coverage.GetValueOrDefault(p.Pid)=="Checked");
        if(!complete)return;
        foreach(var id in s.Directions.Keys.Where(k=>s.Directions[k]=="Render")){
            if(Profiles.GuidPart(id) is not string guid)continue;
            bool playing=s.Edges.Any(e=>e.To==id&&e.Relation=="Endpoint association"&&
                s.Nodes.GetValueOrDefault(e.From) is {Kind:"Session",State:"Active"}&&meters.GetValueOrDefault(e.From)?.Peak>0);
            if(!playing)continue;
            foreach(var name in v.Sections.Where(n=>n.Contains(guid.Trim('{','}'),StringComparison.OrdinalIgnoreCase))){
                if(v.Handles.Any(h=>h.Name==name&&Profiles.Exe("audiodg",h.Process)))continue;
                Add(s,"GEN-002",name,$"Possible orphan section · {name} exists during measured playback. No audio host handle observed.",id);
            }
        }
    }
    internal static void Analyze(Snapshot s){
        var v=s.Vendor;
        var byName=v.Handles.Where(h=>h.Type=="Section").ToLookup(h=>h.Name);
        foreach(var group in byName){
            if(group.Any(h=>Profiles.Exe("audiodg",h.Process))&&group.Any(h=>!Profiles.Exe("audiodg",h.Process)))
                v.Relations.Add(new("",$"Shared channel · {group.Key} exists · held by {Owners(group)}"));
            foreach(var service in v.Services.Where(a=>a.Pid!=null&&a.StartUtc!=null&&group.Any(h=>h.Pid==a.Pid))){
                foreach(var client in v.Tree.Where(p=>p.StartUtc<service.StartUtc&&group.Any(h=>h.Pid==p.Pid)&&!Profiles.Exe("audiodg",p.Name)&&!v.Services.Any(a=>a.Pid==p.Pid)))
                    Add(s,"GEN-003",service.Name,$"Possible stale client · {client.Name} PID {client.Pid} predates {service.Name} · both hold {group.Key}. Communication unverified.");
            }
        }
        foreach(var id in s.Directions.Keys){
            var tokens=v.Matches[id]=new(StringComparer.OrdinalIgnoreCase);
            v.VirtualEvidence[id]=s.Specifications.GetValueOrDefault(id)?.GetValueOrDefault("Topology connectors")=="0"?
                "Possibly virtual · topology reports no connectors":Virtual(id);
            if(Profiles.GuidPart(id) is string guid){
                tokens.Add(guid.Trim('{','}'));
                foreach(var obj in v.Objects.Where(o=>o.Name.Contains(guid.Trim('{','}'),StringComparison.OrdinalIgnoreCase))){
                    var holders=v.Handles.Where(h=>h.Name==obj.Name&&h.Type==obj.Type).ToArray();
                    v.Relations.Add(new(id,$"Endpoint-bound {obj.Type} · {obj.Name} exists · held by {Owners(holders)}"));
                }
            }
            foreach(var file in v.EffectFiles.Where(i=>i.Publisher!=null&&s.Effects.Values.Any(a=>a.Endpoint==id&&string.Equals(a.Dll,i.Path,StringComparison.OrdinalIgnoreCase)))){
                foreach(var service in v.Services.Where(a=>a.Publisher==file.Publisher)){
                    tokens.Add(service.Name);
                    if(service.Version!=null&&file.Version!=null&&service.Version!=file.Version)
                        Add(s,"GEN-001",service.Name,$"Version skew · {service.Name} {service.Version} and {file.Name} {file.Version} share a signer. Different versions may be intentional.",id);
                }
            }
        }
        static string Owners(IEnumerable<Ownership> list)=>string.Join(", ",list.Select(h=>$"{h.Process} PID {h.Pid}").DefaultIfEmpty("unknown"));
    }
}
