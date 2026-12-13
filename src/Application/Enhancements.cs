namespace AudioInspector;

internal static class Enhancements {
    internal const string Key="PKEY_AudioEndpoint_Disable_SysFx";
    internal const string Label="Audio enhancements";
    internal static string Read(Snapshot s,string id){
        var spec=s.Specifications.GetValueOrDefault(id);
        var raw=spec?.GetValueOrDefault(Key);
        var fallback=spec?.GetValueOrDefault("FxProperties Disable_SysFx");
        return raw switch{
            "0"=>"Enabled","1"=>"Disabled",
            null or "property absent" when fallback=="0"=>"Enabled (registry)",
            null or "property absent" when fallback=="1"=>"Disabled (registry)",
            _=>"Unknown · "+(raw??"endpoint property unavailable")
        };
    }
    internal static string State(Snapshot s,string id)=>Read(s,id).Split(' ')[0];
    internal static string Guidance(Snapshot s,string id,string expected="Any"){
        string actual=State(s,id);
        string result=expected=="Any"?"":actual=="Unknown"?$"Expected {expected}. Cannot verify. ":
            actual==expected?"Matches expected setting. ":$"Mismatch. Expected {expected}. ";
        return $"{Label} · {Read(s,id)}. "+result+
            "Use Enabled for a shared-mode enhancement test and Disabled for an effects-off comparison. This setting alone cannot confirm individual APO or hardware processing.";
    }
    internal static string Describe(Assignment a)=>
        $"{a.Name} · {a.Form} slot {a.Slot} · {a.PathType} · modes: {(a.Modes.Length==0?"unknown (no list)":string.Join(", ",a.Modes))} · {a.Runtime}";
    internal static void Record(Snapshot s){
        foreach(var id in s.Directions.Keys){
            if(!s.Specifications.TryGetValue(id,out var spec))s.Specifications[id]=spec=new();
            spec[Label]=Read(s,id);
            if(State(s,id)=="Disabled"&&s.Effects.Values.Any(a=>a.Endpoint==id&&a.PathType=="Software"))
                s.Diagnostics.Add(new("Info","FX-001",s.Nodes.GetValueOrDefault(id)?.Name??id,Label,
                    "Shared-mode enhancements are disabled. Windows still lists software effects for this endpoint.",
                    "For an effects-on test, enable audio enhancements in Windows and reopen the stream. Leave disabled for an effects-off baseline.",id));
        }
    }
}
