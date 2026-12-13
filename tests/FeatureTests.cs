using System.IO;
using System.Text.Json;
using System.Windows.Controls;

namespace AudioInspector;
internal static class FeatureTests {
    public static void Run(){
        static void Assert(bool value,string why){if(!value)throw new Exception(why);}
        string guid=Guid.NewGuid().ToString("B");
        string id="render."+guid;
        var s=new Snapshot();
        s.Add(new(id,"Endpoint","Device","Active","Test",""));
        s.Directions[id]="Render";
        s.Add(new("session:test","Session","App","Active","Test",""));
        s.Edges.Add(new("session:test",id,"Endpoint association"));
        s.Effects["fx"]=new(id,"SFX","Software","Classic",5,"class","Effect","test.dll",[],"Configured");
        s.Specifications[id]=new(){[Enhancements.Key]="1",["FxProperties Disable_SysFx"]="0"};
        Enhancements.Record(s);
        Assert(Enhancements.State(s,id)=="Disabled"&&s.Diagnostics.Any(d=>d.Rule=="FX-001"),"Explicit endpoint value must take priority");
        Assert(Enhancements.Guidance(s,id,"Enabled").Contains("Mismatch"),"Expected enhancement mismatch not shown");
        var reportFx=InspectorReport.Create(s,id,"",new Dictionary<string,Signal>());
        Assert(reportFx.Fields.Any(f=>f.Label=="SFX configuration"&&f.Value.Contains("slot 5"))&&
            reportFx.Fields.Any(f=>f.Label=="MFX configuration"&&f.Value.Contains("No assignment")),"Stage configuration missing");
        var other=new Snapshot();
        other.Directions[id]="Render";
        other.Add(s.Nodes[id]);
        other.Specifications[id]=new(){[Enhancements.Key]="0"};
        Enhancements.Record(other);
        Assert(Enhancements.State(other,id)=="Enabled"&&AuditHistory.Compare(s,other).Any(c=>c.Property==Enhancements.Label),"Setting change missing");
        other.Specifications[id][Enhancements.Key]="unreadable";
        Assert(Enhancements.Guidance(other,id,"Disabled").Contains("Cannot verify"),"Unknown reported as disabled");
        other.Specifications[id][Enhancements.Key]="property absent";
        Assert(Enhancements.State(other,id)=="Unknown","Missing property assumed enabled");
        other.Specifications[id]["FxProperties Disable_SysFx"]="1";
        Assert(Enhancements.Read(other,id)=="Disabled (registry)","Missing fallback label");
        var v=s.Vendor;
        v.ServiceComplete=v.ProcessComplete=v.ModuleComplete=true;
        var now=DateTime.UtcNow;
        v.Services.Add(new("TestSvc","Running",10,now,"test.exe","1","Example signer"));
        v.Tree.AddRange([new(10,0,0,"test.exe",now,null,null,false),new(11,10,1,"child.exe",now,"--opt",null,true),
            new(12,0,0,"audiodg.exe",now,null,null,false),new(13,0,1,"client.exe",now.AddMinutes(-1),null,null,false)]);
        v.Modules.Add(new("test.dll","test.dll","2","Example signer",12));
        v.EffectFiles.Add(v.Modules[0]);
        string channel=@"\BaseNamedObjects\Example-"+guid;
        string orphan=channel+"-other";
        v.Objects.AddRange([new("Section",channel),new("Section",orphan)]);
        v.Sections.AddRange([channel,orphan]);
        foreach(var p in v.Tree){
            v.Handles.Add(new(p.Pid,p.Name,"Section",channel));
            v.Coverage[p.Pid]="Checked";
        }
        var errors=new List<string>();
        Assert(Profiles.Load(errors,Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString())).Count==0&&errors.Count==0,"Missing folder rejected");
        using(var disabled=new HostTraffic())Assert(disabled.Report()==null,"Traffic must start disabled");
        var pairs=new TrafficPairs();
        pairs.Update(v);
        pairs.Observe("ALPC","1",true,10,now);
        pairs.Observe("ALPC","1",false,11,now);
        pairs.Observe("ALPC","2",true,12,now);
        pairs.Observe("ALPC","2",false,12,now);
        Assert(pairs.Report("").Rows.Length==0,"Non-host or loopback traffic leaked");
        pairs.Observe("ALPC","3",true,12,now);
        pairs.Observe("ALPC","3",false,10,now.AddMilliseconds(4));
        pairs.Observe("RPC","4",false,12,now.AddMilliseconds(3));
        pairs.Observe("RPC","4",true,11,now);
        pairs.Observe("RPC","",true,12,now);
        var report=pairs.Report("");
        Assert(report.Rows.Length==2&&report.Rows.All(r=>r.HostPid==12)&&report.Unresolved==1&&
            report.Rows.Any(r=>r.PeerPid==10&&r.Direction.StartsWith("Outbound"))&&report.Rows.Any(r=>r.PeerPid==11&&r.Direction.StartsWith("Inbound")),"Incorrect host traffic attribution");
        pairs.Observe("ALPC","5",true,12,now);
        pairs.ClearPending();
        pairs.Observe("ALPC","5",false,10,now);
        Assert(pairs.Report("").Rows.All(r=>r.Count==1),"Traffic paired across a pause");
        var reused=new VendorSample();
        reused.Tree.AddRange(v.Tree.Select(p=>p.Pid==12?p with{StartUtc=now.AddSeconds(1)}:p));
        pairs.Update(reused);
        Assert(pairs.Report("").Rows.Length==0,"Traffic retained across PID reuse");
        var hostPanel=new HostHandles(v);
        Assert(hostPanel.Rows.Length==1 && hostPanel.Preview=="1 section" && hostPanel.Rows[0].Name==channel && hostPanel.Rows[0].Pid==12 && hostPanel.Title.Contains("PID 12"),"Missing audio host preview or incorrect owner");
        Relations.Analyze(s);
        var meters=new Dictionary<string,Signal>{["session:test"]=new("Playback",0,2,3,48000,"Test","None",[])};
        Relations.Playback(s,meters);
        Assert(!s.Diagnostics.Any(d=>d.Rule=="GEN-002"),"Silence flagged as playback");
        meters["session:test"]=meters["session:test"] with{Peak=.1};
        Relations.Playback(s,meters);
        Relations.SinceExport(s,new(){["TestSvc"]="old.exe"});
        Assert(v.Relations.Any(r=>r.Text.StartsWith("Shared channel"))&&Enumerable.Range(1,4).All(i=>s.Diagnostics.Any(d=>d.Rule==$"GEN-{i:000}")),"Profile-free relations incomplete");
        var feature=new Feature("Test","claimed","endpoint",[new(Service:"TestSvc",State:"Running"),new(Child:"child.exe",Args:"opt"),
            new(Section:"Example-{endpoint}",Holders:["audiodg","child"]),new(Module:"test*"),new(VersionEqual:["test.exe","test.dll"])]);
        var profile=new Profile("Example",new([],["TestSvc"],[]),[feature]);
        Profiles.Apply(s,profile);
        Assert(v.Features.Single().Checks.Select(c=>c.Met).SequenceEqual(new bool?[]{true,true,true,true,false})&&s.Diagnostics.Count(d=>d.Rule=="FEAT-001")==1,"Requirement states incorrect");
        var panel=new VendorPanel(id,740);
        panel.Show(v);
        var control=panel.Children.OfType<StackPanel>().Single().Children.OfType<Expander>().Single();
        Assert(((StackPanel)control.Content).Children.Count==5,"Feature checks missing from panel");
        v.Handles.RemoveAll(h=>h.Pid==11);
        v.Handles.Add(new(11,"child.exe","Section",@"\Sessions\1"+channel));
        Assert(Profiles.Evaluate(profile,feature,v,id).Checks[2].Met==false,"Different namespaces joined");
        v.Coverage[11]="Unknown";
        Assert(Profiles.Evaluate(profile,feature,v,id).Checks[2].Met==null,"Unavailable holder shown as absent");
        var empty=new VendorSample{ServiceComplete=true,ProcessComplete=true,ModuleComplete=true};
        var selected=FeatureLearning.Diff(empty,v).Where(d=>d.Kind=="Section"&&d.Name==channel).Single();
        var json=FeatureLearning.Preview(profile,"New",[selected.Requirement!],[id],true);
        var learned=Profiles.Parse(json);
        Assert(learned.Features.Length==2&&learned.Features[1].Needs[0].Section=="Example-{endpoint}"&&learned.Features[1].Confidence=="claimed","Learned profile invalid");
        Assert(FeatureLearning.Verify(learned,learned.Features[1],id,v,empty).Contains("TURNED RED"),"Reverse test failed");
        try{Profiles.Parse(json.Replace("claimed","unsupported"));throw new Exception("Invalid confidence accepted");}catch(JsonException){}
        Assert(JsonSerializer.Serialize(s).Contains("Shared channel"),"Missing JSON evidence");
    }
}
