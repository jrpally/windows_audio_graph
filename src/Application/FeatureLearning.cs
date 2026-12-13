using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace AudioInspector;

internal record Delta(string Kind,string Change,string Name,Need? Requirement);
internal static class FeatureLearning {
    static IEnumerable<(string Kind,string Key,Need Need)> Items(VendorSample v){
        foreach(var o in v.Objects.Where(o=>o.Type is "Section" or "Event")){
            string name=Path.GetFileName(o.Name);
            yield return (o.Type,o.Name,o.Type=="Section"?new(Section:name):new(Event:name));
        }
        foreach(var h in v.Handles.Where(h=>Profiles.Exe("audiodg",h.Process))){
            string name=Path.GetFileName(h.Name);
            yield return ("Audio engine handles",h.Type+" · "+h.Name,h.Type switch{
                "Section"=>new(Section:name,Holders:["audiodg"]),
                "Event"=>new(Event:name,Holders:["audiodg"]),
                "Mutant"=>new(Mutant:name,Holders:["audiodg"]),
                _=>new(Semaphore:name,Holders:["audiodg"])});
        }
        foreach(var proc in v.Tree)
            yield return ("Processes",$"{proc.Name} · PID {proc.Pid} · {proc.StartUtc:O}",proc.ServiceChild?new(Child:proc.Name):new(Process:proc.Name));
        foreach(var m in v.Modules)
            yield return ("Audio engine modules",m.Path,new(Module:m.Name));
    }
    internal static IEnumerable<Delta> Diff(VendorSample a,VendorSample b){
        var left=Items(a).DistinctBy(x=>(x.Kind,x.Key)).ToDictionary(x=>(x.Kind,x.Key),x=>x.Need);
        var right=Items(b).DistinctBy(x=>(x.Kind,x.Key)).ToDictionary(x=>(x.Kind,x.Key),x=>x.Need);
        foreach(var key in left.Keys.Union(right.Keys)){
            bool added=right.ContainsKey(key);
            if(added&&left.ContainsKey(key))continue;
            var need=added?right[key]:left[key] with{Absent=true};
            bool complete=key.Kind switch{
                "Processes"=>a.ProcessComplete&&b.ProcessComplete,
                "Audio engine modules"=>a.ModuleComplete&&b.ModuleComplete,
                "Audio engine handles"=>Hosts(a)&&Hosts(b),
                _=>a.Errors.Count==0&&b.Errors.Count==0
            };
            yield return new(key.Kind,complete?(added?"Added":"Removed"):"Coverage changed",key.Key,complete?need:null);
        }
        foreach(var name in a.Services.Concat(b.Services).Select(s=>s.Name).Distinct()){
            var old=a.Services.FirstOrDefault(s=>s.Name==name);
            var now=b.Services.FirstOrDefault(s=>s.Name==name);
            if(old==now)continue;
            string Describe(ServiceReading? s)=>s==null?"not observed":$"{s.State} PID {s.Pid} · {s.Version} · {s.ImagePath}";
            yield return new("Services",name,Describe(old)+" → "+Describe(now),!a.ServiceComplete||!b.ServiceComplete?null:
                new(Service:name,State:(now??old)!.State,Absent:now==null?true:null));
        }
        static bool Hosts(VendorSample v){
            var hosts=v.Tree.Where(p=>Profiles.Exe("audiodg",p.Name)).ToArray();
            return v.ProcessComplete&&hosts.Length>0&&hosts.All(p=>v.Coverage.GetValueOrDefault(p.Pid)=="Checked");
        }
    }

    static readonly Regex GuidToken=new(@"\{?[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}\}?",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static string Preview(Profile? existing,string name,IEnumerable<Need> selected,IEnumerable<string> endpoints,bool glob){
        var ids=endpoints.Select(Profiles.GuidPart).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool bound=false;
        string? Pattern(string? input)=>input==null?null:GuidToken.Replace(input,m=>{
            if(ids.Contains(Guid.Parse(m.Value).ToString("B"))){
                bound=true;
                return m.Value.StartsWith('{')?"{endpoint}":"{endpointBare}";
            }
            return glob?"*":m.Value;
        });
        var needs=selected.Select(n=>n with{Section=Pattern(n.Section),Event=Pattern(n.Event),Mutant=Pattern(n.Mutant),Semaphore=Pattern(n.Semaphore)})
            .DistinctBy(n=>JsonSerializer.Serialize(n,Profiles.Options)).ToArray();
        var feature=new Feature(name.Trim(),"claimed",bound?"endpoint":"system",needs);
        var profile=existing??new Profile("Local",new([],[],[]),[]);
        var json=JsonSerializer.Serialize(profile with{Features=[..profile.Features,feature]},Profiles.Options);
        Profiles.Parse(json);
        return json;
    }
    internal static string Verify(Profile profile,Feature feature,string? id,VendorSample a,VendorSample b){
        var first=Profiles.Evaluate(profile,feature,a,id);
        var last=Profiles.Evaluate(profile,feature,b,id);
        string State(bool? value)=>value switch{true=>"met",false=>"not met",_=>"unknown"};
        return first.Label+"\n"+string.Join("\n",first.Checks.Zip(last.Checks,(x,y)=>
            $"{(x.Met==true&&y.Met==false?"TURNED RED · ":"")}{x.Item} ({first.Confidence}) · {State(x.Met)} → {State(y.Met)} · {y.Reason}"));
    }
}
