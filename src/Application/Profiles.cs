using System.IO;
using System.IO.Enumeration;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace AudioInspector;

public record CheckResult(string Item,bool? Met,string Reason);
public record FeatureResult(string Vendor,string Name,string Confidence,string? Endpoint,CheckResult[] Checks){
    public string Label=>$"{Vendor} · {Name} ({Confidence})";
    public string Status=>Checks.Any(c=>c.Met==false)?"not ready":Checks.Any(c=>c.Met==null)?"cannot check":"prerequisites met";
}
internal record MatchRules(string[] Publishers,string[] Services,string[] Modules);
internal record Profile(string Vendor,MatchRules Match,Feature[] Features);
internal record Feature(string Name,string Confidence,string Scope,Need[] Needs);
internal record Need(string? Service=null,string? State=null,string? Child=null,string? Args=null,string? Section=null,
    string[]? Holders=null,string? Module=null,string[]? VersionEqual=null,string? Event=null,string? Process=null,bool? Absent=null,string? Mutant=null,string? Semaphore=null);

internal static class Profiles {
    internal static string Folder=>Path.Combine(AppContext.BaseDirectory,"profiles");
    internal static readonly JsonSerializerOptions Options=new(){
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,AllowDuplicateProperties=false
    };
    internal static Profile Parse(string json){
        var p=JsonSerializer.Deserialize<Profile>(json,Options);
        static bool Bad(string? s)=>string.IsNullOrWhiteSpace(s);
        if(p==null||Bad(p.Vendor)||p.Match==null||new[]{p.Match.Services,p.Match.Publishers,p.Match.Modules}.Any(a=>a==null||a.Any(Bad))
            ||p.Features is not {Length:>0})throw new JsonException("Expected vendor, match arrays and at least one feature.");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var f in p.Features){
            if(f==null||Bad(f.Name)||!names.Add(f.Name)||f.Scope is not ("endpoint" or "system")||f.Confidence is not ("verified" or "claimed")
                ||f.Needs is not {Length:>0})throw new JsonException("Check feature name, confidence, scope and needs.");
            foreach(var n in f.Needs){
                if(n==null)throw new JsonException("Empty requirement.");
                var kinds=new[]{n.Service,n.Child,n.Section,n.Event,n.Mutant,n.Semaphore,n.Module,n.Process,n.VersionEqual==null?null:"versions"};
                if(kinds.Count(x=>x!=null)!=1||kinds.Any(x=>x!=null&&Bad(x))||
                    (n.Service!=null)!=(n.State!=null)||n.State!=null&&Bad(n.State)||n.Args!=null&&n.Child==null||
                    n.Holders!=null&&(n.Section==null&&n.Event==null&&n.Mutant==null&&n.Semaphore==null||n.Holders.Any(Bad))||
                    n.VersionEqual!=null&&(n.VersionEqual.Length!=2||n.VersionEqual.Any(Bad))||
                    f.Scope=="system"&&kinds.Any(x=>x?.Contains("{endpoint}")==true||x?.Contains("{endpointBare}")==true))
                    throw new JsonException($"Invalid requirement in {f.Name} ({f.Confidence}).");
            }
        }
        return p;
    }
    internal static List<Profile> Load(List<string> problems,string? folder=null){
        var result=new List<Profile>();
        folder??=Folder;
        if(!Directory.Exists(folder))return result;
        try{
            foreach(var file in Directory.GetFiles(folder,"*.json")){
                try{result.Add(Parse(File.ReadAllText(file)));}
                catch(Exception e){problems.Add($"Invalid profile {Path.GetFileName(file)} · {e.Message}");}
            }
        }catch(Exception e){problems.Add("Profiles unavailable. "+e.Message);}
        return result;
    }
    internal static bool Exe(string pattern,string name)=>Glob(pattern.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?pattern:pattern+".exe",name);
    internal static bool Glob(string pattern,string? value)=>value!=null&&FileSystemName.MatchesSimpleExpression(pattern,value,true);
    internal static string? GuidPart(string endpoint)=>Guid.TryParse(endpoint.Split('.').Last(),out var g)?g.ToString("B"):null;
    internal static bool Matches(Profile p,VendorSample v){
        var m=p.Match;
        return m.Services.Length+m.Modules.Length+m.Publishers.Length==0||
            v.Services.Any(s=>m.Services.Any(n=>Glob(n,s.Name)))||v.Modules.Any(i=>m.Modules.Any(n=>Glob(n,i.Name)))||
            v.Services.Select(s=>s.Publisher).Concat(v.Modules.Concat(v.EffectFiles).Select(i=>i.Publisher))
                .Any(x=>x!=null&&m.Publishers.Any(t=>x.Contains(t,StringComparison.OrdinalIgnoreCase)));
    }
    internal static void Apply(Snapshot s,Profile p){
        if(!Matches(p,s.Vendor))return;
        foreach(var f in p.Features)
        foreach(string? id in f.Scope=="system"?new string?[]{null}:s.Directions.Keys.ToArray()){
            var row=Evaluate(p,f,s.Vendor,id);
            s.Vendor.Features.Add(row);
            foreach(var check in row.Checks.Where(c=>c.Met==false))
                s.Diagnostics.Add(new("Warning","FEAT-001",id==null?"System":s.Nodes.GetValueOrDefault(id)?.Name??id,row.Label,
                    $"{row.Label} not ready: {check.Item} · {check.Reason}","Verify this prerequisite against the profile and capture again.",id??""));
        }
    }
    internal static FeatureResult Evaluate(Profile p,Feature f,VendorSample v,string? endpoint)=>
        new(p.Vendor,f.Name,f.Confidence,endpoint,f.Needs.Select(n=>{
            var result=Check(n,v,endpoint,p);
            return n.Absent==true?new CheckResult("Absence of "+result.Item,!result.Met,result.Reason):result;
        }).ToArray());

    static CheckResult Check(Need n,VendorSample v,string? endpoint,Profile profile){
        CheckResult Missing(string label,bool complete)=>complete?new(label,false,"Not observed"):new(label,null,"Inventory incomplete or access restricted");
        if(n.Service is string service){
            string label=service+" · "+n.State;
            var s=v.Services.FirstOrDefault(x=>x.Name.Equals(service,StringComparison.OrdinalIgnoreCase));
            return s==null?Missing(label,v.ServiceComplete):new(label,s.State=="Unknown"?null:s.State.Equals(n.State,StringComparison.OrdinalIgnoreCase),s.State);
        }
        if((n.Child??n.Process) is string exe){
            var label=(n.Child!=null?"Service child ":"Process ")+exe+(n.Args==null?"":" · "+n.Args);
            var roots=v.Services.Where(s=>s.Pid!=null&&profile.Match.Services.Any(t=>Glob(t,s.Name))).Select(s=>(int)s.Pid!.Value).ToHashSet();
            bool Related(ProcessInfo proc){
                if(n.Child==null)return true;
                if(!proc.ServiceChild)return false;
                if(profile.Match.Services.Length==0)return true;
                var seen=new HashSet<int>();
                while(seen.Add(proc.Parent)){
                    if(roots.Contains(proc.Parent))return true;
                    var parent=v.Tree.FirstOrDefault(x=>x.Pid==proc.Parent);
                    if(parent==null)break;
                    proc=parent;
                }
                return false;
            }
            var children=v.Tree.Where(x=>Exe(exe,x.Name)&&Related(x)).ToArray();
            var found=children.FirstOrDefault(x=>n.Args==null||x.CommandLine?.Contains(n.Args,StringComparison.OrdinalIgnoreCase)==true);
            if(found!=null)return new(label,true,$"PID {found.Pid} · session {found.Session}");
            if(n.Args!=null&&children.Any(x=>x.CommandLine==null))return new(label,null,"Command line unavailable");
            return Missing(label,v.ProcessComplete&&(n.Child==null||v.ServiceComplete));
        }
        if(n.Module is string module){
            var m=v.Modules.FirstOrDefault(x=>Glob(module,x.Name));
            return m==null?Missing(module,v.ModuleComplete):new(module,true,$"Loaded in audiodg PID {m.Pid}");
        }
        if(n.VersionEqual is {} pair){
            string label=string.Join(" = ",pair);
            string? Version(string file){
                var values=v.Services.Where(s=>Glob(file,Path.GetFileName(s.ImagePath))).Select(s=>s.Version)
                    .Concat(v.Modules.Concat(v.EffectFiles).Where(i=>Glob(file,i.Name)).Select(i=>i.Version))
                    .Concat(v.Tree.Where(p=>p.ServiceChild&&p.ImagePath!=null&&Glob(file,p.Name)).Select(p=>SystemProbe.Image(p.ImagePath!).Version))
                    .OfType<string>().Distinct().ToArray();
                return values.Length==1?values[0]:null;
            }
            var a=Version(pair[0]);var b=Version(pair[1]);
            return new(label,a==null||b==null?null:a==b,$"{a??"unknown"} / {b??"unknown"} · missing or ambiguous versions cannot be compared");
        }
        string pattern=(n.Section??n.Event??n.Mutant??n.Semaphore)!;
        if(pattern.Contains("{endpoint}")||pattern.Contains("{endpointBare}")){
            if(endpoint==null||GuidPart(endpoint) is not string guid)return new(pattern,null,"Endpoint GUID unavailable");
            pattern=pattern.Replace("{endpoint}",guid).Replace("{endpointBare}",guid.Trim((char)123,(char)125));
        }
        string kind=n.Section!=null?"Section":n.Event!=null?"Event":n.Mutant!=null?"Mutant":"Semaphore";
        var holders=n.Holders??[];
        string title=pattern+(holders.Length>0?" · held by "+string.Join(" and ",holders):" · exists");
        var objects=v.Objects.Where(o=>o.Type==kind&&Glob(pattern,Path.GetFileName(o.Name))).ToArray();
        if(objects.Length==0)return Missing(title,v.Errors.Count==0);
        bool unknown=false;
        foreach(var o in objects){
            var missing=holders.Where(h=>!v.Handles.Any(x=>x.Name==o.Name&&x.Type==kind&&Exe(h,x.Process))).ToArray();
            if(missing.Length==0)return new(title,true,"Exists · "+o.Name);
            unknown|=missing.All(h=>!v.ProcessComplete||v.Tree.Any(p=>Exe(h,p.Name)&&v.Coverage.GetValueOrDefault(p.Pid)!="Checked"));
        }
        if(unknown||v.Errors.Count>0)return new(title,null,v.Coverage.Values.Contains("holders: unknown (run as Administrator)")?
            "Exists · holders: unknown (run as Administrator)":"Exists · holder coverage incomplete");
        return new(title,false,"Exists · required holders not observed together");
    }
}
