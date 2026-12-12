namespace AudioInspector;

internal static class DeviceProfile {
    public static string Transition(string? old,string? state)=> (old,state) switch{
        (null,_)=>"Endpoint first seen",
        (_,null)=>"Endpoint no longer observed",
        ("Disabled","Active")=>"Device enabled",
        ("Unplugged" or "Absent","Active")=>"Device connected",
        (_,"Disabled")=>"Device disabled",
        (_,"Absent" or "Unplugged")=>"Device disconnected",
        _=>"Device state changed"
    };

    internal static string Sku(Snapshot s,string id)=>
        s.Specifications.GetValueOrDefault(id)?.FirstOrDefault(p=>p.Key.Contains("SKU",StringComparison.OrdinalIgnoreCase)).Value
        ??"Unknown · no SKU reported by Windows";

    internal static string Describe(Snapshot s,string id){
        var rows=new List<string>{
            s.Nodes.GetValueOrDefault(id)?.Name??"Unresolved endpoint",id,
            "Direction: "+s.Directions.GetValueOrDefault(id,"Unknown"),
            "SKU: "+Sku(s,id)
        };
        foreach(var pair in s.Specifications.GetValueOrDefault(id)??new())
            rows.Add(pair.Key+": "+pair.Value);
        if(s.Offload.TryGetValue(id,out var capability))rows.Add("Media offload: "+capability);
        rows.Add("Configured effects");
        rows.AddRange(s.Effects.Values.Where(a=>a.Endpoint==id).OrderBy(a=>a.Slot)
            .Select(a=>$"{a.Stage} · {a.PathType} · slot {a.Slot} · {a.Name} · {a.Clsid}\n{a.Runtime}")
            .DefaultIfEmpty("No assignments observed"));
        return string.Join("\n",rows);
    }
}
