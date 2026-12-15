namespace AudioInspector;

internal static class SessionEvidence {
    // Meter-only preview. Never publish this as a completed diagnostic inventory.
    internal static Snapshot Preview(RouteFrame frame){
        var sample=new Snapshot();
        foreach(var route in frame.Routes.DistinctBy(r=>r.EndpointId)){
            sample.Directions[route.EndpointId]=route.Signal.Direction=="Playback"?"Render":"Capture";
            sample.Add(new(route.EndpointId,"Endpoint",route.EndpointName,"Active","Live WASAPI meter",route.EndpointId));
        }
        Supplement(sample,frame);
        return sample;
    }

    internal static bool Reconcile(Snapshot s,RouteFrame frame,Action<string,string,string,string>? notify=null){
        var seen=new HashSet<string>();
        var endpoints=new HashSet<string>();
        bool changed=false;
        void Update(string id,string endpoint,string state){
            var node=s.Nodes[id];
            if(node.State==state)return;
            s.Add(node with{State=state,Name=state+" session"});
            changed=true;
            notify?.Invoke(id,endpoint,node.State,state);
        }
        var added=frame.Routes.Where(r=>r.State=="Active"&&r.SessionId.Length>0&&!s.Nodes.ContainsKey("session:"+r.SessionId))
            .Select(r=>"session:"+r.SessionId).ToHashSet();
        if(added.Count>0)Supplement(s,frame);
        foreach(var route in frame.Routes){
            if(route.SessionId.Length==0){endpoints.Add(route.EndpointId);continue;}
            string id="session:"+route.SessionId;
            seen.Add(id);
            if(!s.Directions.ContainsKey(route.EndpointId))continue;
            if(added.Remove(id)){
                changed=true;
                notify?.Invoke(id,route.EndpointId,"Unobserved","Active");
            }else if(s.Nodes.ContainsKey(id)){
                if(route.State is "Active" or "Inactive" or "Expired")Update(id,route.EndpointId,route.State);
            }
        }
        if(frame.Gaps.Count==0)
            foreach(var edge in s.Edges)
                if(endpoints.Contains(edge.To)&&edge.From.StartsWith("session:")&&!seen.Contains(edge.From)
                    &&s.Nodes.TryGetValue(edge.From,out var n)&&n.State=="Active")
                    Update(edge.From,edge.To,"Expired");
        return changed;
    }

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
