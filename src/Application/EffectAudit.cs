using System.Diagnostics;
using System.IO;
using System.Reflection.PortableExecutable;

namespace AudioInspector;

public record LibraryInfo(string State,string Architecture,string Version,string Publisher);
public record Finding(string Severity,string Rule,string Device,string Component,string Evidence,string NextCheck,string Id);

internal static class EffectAudit {
    internal static LibraryInfo Inspect(string? path){
        LibraryInfo Unknown(string reason)=>new(reason,"Unknown","Unknown","Unknown");
        if(string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return Unknown("Unknown · no absolute DLL path");
        if(path.StartsWith(@"\\"))return Unknown("Unknown · remote path skipped");
        try{
            using var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var pe=new PEReader(file);
            var header=pe.PEHeaders.CoffHeader;
            if(!header.Characteristics.HasFlag(Characteristics.Dll))return Unknown("Invalid · PE is not a DLL");
            var version=FileVersionInfo.GetVersionInfo(path);
            return new("Readable",header.Machine.ToString(),version.FileVersion??"Unknown",version.CompanyName??"Unknown");
        }catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException){return Unknown("Missing");}
        catch(BadImageFormatException){return Unknown("Invalid · unreadable PE header");}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException){
            return Unknown("Unknown · "+e.Message);
        }
    }

    internal static string Expected(Snapshot snapshot,string endpoint,string query){
        var matches=snapshot.Effects.Where(pair=>{
            var effect=pair.Value;
            var publisher=snapshot.Libraries.GetValueOrDefault(pair.Key)?.Publisher;
            return new[]{effect.Name,effect.Clsid,effect.Dll,publisher}.Any(value=>value?.Contains(query,StringComparison.OrdinalIgnoreCase)==true);
        }).Select(pair=>pair.Value).ToArray();
        var local=matches.Where(a=>a.Endpoint==endpoint).ToArray();
        if(local.Length>0)return $"Configured in {local.Length} slots or list entries · "+string.Join(", ",local.Select(a=>a.Stage+" "+a.PathType).Distinct())+". Execution unknown without instance telemetry.";
        var other=matches.Select(a=>snapshot.Nodes.GetValueOrDefault(a.Endpoint)?.Name??a.Endpoint).Distinct();
        return matches.Length>0?"No matching assignment observed here. Matches on "+string.Join(", ",other)+". Check endpoint routing and package eligibility."
            :"No matching assignment observed in inventory. Verify the driver package, effect name and registry access.";
    }

    internal static void Run(Snapshot snapshot){
        var cache=new Dictionary<string,LibraryInfo>(StringComparer.OrdinalIgnoreCase);
        var groups=snapshot.Effects.GroupBy(pair=>(pair.Value.Endpoint,pair.Value.Stage,pair.Value.PathType));
        foreach(var group in groups){
            string device=snapshot.Nodes.GetValueOrDefault(group.Key.Endpoint)?.Name??group.Key.Endpoint;
            foreach(var (id,effect) in group){
                var path=effect.Dll??"";
                if(!cache.TryGetValue(path,out var info))cache[path]=info=Inspect(path);
                snapshot.Libraries[id]=info;
                void Add(string severity,string rule,string detail,string next){
                    snapshot.Diagnostics.Add(new(severity,rule,device,$"{effect.Stage} · {effect.PathType} · {effect.Name}",detail,next,id));
                }
                if(info.State=="Missing" || info.State.StartsWith("Invalid"))
                    Add("Error","APO-001",info.State+" · "+path,"Compare the registered file and driver package with a working installation.");
                else if(info.State!="Readable")
                    Add("Unknown","APO-002",info.State,"Check the class registration, file path and read permissions.");
                if(effect.Runtime.StartsWith("Configured"))
                    Add("Info","APO-004",effect.Runtime,"Reproduce with an eligible stream. Check the mode, offload path and host again.");
                if(group.Count(p=>p.Value.Clsid.Equals(effect.Clsid,StringComparison.OrdinalIgnoreCase))>1)
                    Add("Warning","APO-005","Repeated class in the same stage and path.","Inspect slot order and driver INF. Duplicate execution is unverified.");
                if(group.Select(p=>p.Value.Form).Distinct().Count()>1)
                    Add("Warning","APO-006","Classic and composite assignments coexist.","Compare both property lists with the intended driver configuration.");
            }
        }
    }
}

internal record Change(DateTime TimeUtc,string Device,string Component,string Property,string Before,string After,string Details="");
internal static class AuditHistory {
    internal static IEnumerable<Change> Compare(Snapshot previous,Snapshot current){
        foreach(var id in previous.Nodes.Keys.Union(current.Nodes.Keys)){
            var before=previous.Nodes.GetValueOrDefault(id);
            var after=current.Nodes.GetValueOrDefault(id);
            var node=(after??before)!;
            var oldEffect=previous.Effects.GetValueOrDefault(id);
            var effect=current.Effects.GetValueOrDefault(id);
            string? endpoint=(effect??oldEffect)?.Endpoint;
            endpoint??=current.Edges.Concat(previous.Edges).FirstOrDefault(e=>e.From==id && e.Relation=="Endpoint association")?.To;
            if(node.Kind=="Endpoint")endpoint=id;
            string device=endpoint==null?node.Kind:(current.Nodes.GetValueOrDefault(endpoint)??previous.Nodes.GetValueOrDefault(endpoint))?.Name??endpoint;
            var assignment=effect??oldEffect;
            string label=assignment==null?node.Name:$"{assignment.Stage} · {assignment.PathType} · {node.Name}";
            Change Row(string field,string? a,string? b)=>new(current.FinishedUtc,device,label,field,a??"Unobserved",b??"Unobserved");
            if(node.Kind=="Endpoint"){
                var leftSpecs=previous.Specifications.GetValueOrDefault(id)??new();
                var rightSpecs=current.Specifications.GetValueOrDefault(id)??new();
                if(before!=null && after!=null){
                    foreach(var key in leftSpecs.Keys.Union(rightSpecs.Keys)){
                        var oldValue=leftSpecs.GetValueOrDefault(key);
                        var newValue=rightSpecs.GetValueOrDefault(key);
                        if(oldValue!=newValue)yield return Row(key,oldValue,newValue);
                    }
                    if(before.Name!=after.Name)yield return Row("Device name",before.Name,after.Name);
                    if(previous.Offload.GetValueOrDefault(id)!=current.Offload.GetValueOrDefault(id))
                        yield return Row("Media offload",previous.Offload.GetValueOrDefault(id),current.Offload.GetValueOrDefault(id));
                }
                if(before?.State!=after?.State){
                    string action=DeviceProfile.Transition(before?.State,after?.State);
                    yield return Row(action,before?.State,after?.State) with{Details=DeviceProfile.Describe(after==null?previous:current,id)};
                }
                continue;
            }
            if(before?.State!=after?.State)yield return Row(node.Kind=="APO"?before==null?"Effect assigned":after==null?"Assignment disappeared":"Host observation":"State",before?.State,after?.State);
            if(oldEffect==null || effect==null)continue;
            if(oldEffect.Dll!=effect.Dll)yield return Row("DLL",oldEffect.Dll,effect.Dll);
            string a=string.Join(", ",oldEffect.Modes),b=string.Join(", ",effect.Modes);
            if(a!=b)yield return Row("Modes",a,b);
            var left=previous.Libraries.GetValueOrDefault(id);
            var right=current.Libraries.GetValueOrDefault(id);
            if(left!=right)yield return Row("Library",left?.ToString(),right?.ToString());
        }
    }
}
