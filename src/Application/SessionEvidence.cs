namespace AudioInspector;

internal static class SessionEvidence {
    internal static void Supplement(Snapshot s,RouteFrame frame){
        foreach(var route in frame.Routes){
            if(route.SessionId.Length==0||route.State!="Active"||!s.Directions.ContainsKey(route.EndpointId))continue;
            string id="session:"+route.SessionId;
            if(s.Nodes.ContainsKey(id))continue;
            s.Add(new(id,"Session","Active session","Active","Live WASAPI meter",route.SessionId));
            s.Edges.Add(new(id,route.EndpointId,"Endpoint association"));
            if(!int.TryParse(route.OwnerPid,out int pid))continue;
            var key="pid:"+pid;
            var proc=s.Vendor.Tree.FirstOrDefault(p=>p.Pid==pid);
            var name=pid==0?"System sounds":proc==null?$"PID {pid}":$"{System.IO.Path.GetFileNameWithoutExtension(proc.Name)} · {pid}";
            if(!s.Nodes.ContainsKey(key))s.Add(new(key,"Process",name,"Observed","Live WASAPI meter",route.Association));
            s.Edges.Add(new(key,id,route.Association));
        }
    }
    internal static string Describe(Snapshot s,string process){
        var sessions=s.Edges.Where(e=>e.From==process).Select(e=>s.Nodes.GetValueOrDefault(e.To))
            .OfType<Node>().Where(n=>n.Kind=="Session").DistinctBy(n=>n.Id).ToArray();
        var active=sessions.Count(n=>n.State=="Active");
        return $"{active} active Windows audio session(s) across {sessions.Length} observed for this PID. An application can mix multiple sources into one session. Window and tab counts cannot be inferred from session meters.";
    }
}
