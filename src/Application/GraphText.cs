using System.Text;

namespace AudioInspector;

internal static class GraphText {
    static string Level(double? value)=>value switch{
        null=>"Unavailable", <=0=>"Silent", _=>$"{20*Math.Log10(value.Value):F1} dBFS"
    };

    internal static string Create(Snapshot snapshot,PipelineDiagram render,PipelineDiagram capture,
        IReadOnlyDictionary<string,Signal> meters,AudioEvents? trace,DateTime? sampledUtc,bool example,bool includeInactive){
        var text=new StringBuilder();
        void Line(string value="")=>text.AppendLine(value);
        Line("WINDOWS AUDIO PIPELINE INSPECTOR");
        Line($"Inventory UTC: {snapshot.FinishedUtc:u} | {snapshot.OS}");
        Line($"Meter sample UTC: {sampledUtc?.ToString("O")??"Unavailable"}");
        Line(snapshot.PlayerStatus+" · player observations have no verified endpoint association");
        foreach(var app in snapshot.PlayingMediaApps)Line("Media controls playing · "+app);
        if(snapshot.ChromeTabs is {} browser)
            foreach(var tab in browser.Tabs)Line($"Chrome recent audio · window {tab.WindowId} · tab {tab.TabId} · muted {tab.Muted} · {browser.Utc:O}");
        Line($"Trace: {trace?.Status??"Disabled"}");
        Line($"Include inactive devices: {includeInactive}");
        Line("Arrows follow signal direction. Inferred links describe possible routing.");
        Line("A loaded DLL does not establish APO execution. Peaks belong to sessions or devices.");
        void Meter(string id){
            if(!meters.TryGetValue(id,out var signal)){
                Line("    Meter unavailable");
                return;
            }
            Line($"    {signal.Direction} peak {Level(signal.Peak)} | {signal.Source}");
            bool session=id.StartsWith("session:");
            var facts=session?trace?.Find(id[8..]):null;
            if(session){
                if(facts==null)Line("    Stream format unavailable | mode, sharing, codec and offload unknown (no correlated event)");
                else Line($"    Stream: {ChannelPanel.Layout(facts.Channels,facts.Mask)} | {facts.Rate} Hz | Mode {facts.Mode} | Sharing {facts.Share} | Codec {facts.Codec} | Offload {facts.Offload}");
            }else Line($"    Device mix: {ChannelPanel.Layout(signal.Channels,signal.Mask)} | {signal.Rate} Hz | Spatial {signal.Spatial}");
            uint mask=session?facts?.Mask??0:signal.Mask;
            if(session && mask==0 && signal.Peaks.Length is 1 or 2 or 4 or 6 or 8)Line("    Channel order assumed");
            var names=session?ChannelPanel.SessionNames(signal.Peaks.Length,mask):ChannelPanel.Names(signal.Peaks.Length,mask);
            for(int i=0;i<names.Length;i++)Line($"      {names[i]}  {Level(signal.Peaks[i])}");
        }
        void Section(string heading,PipelineDiagram diagram,bool synthetic){
            Line();
            Line("=== "+heading+" ===");
            var boxes=diagram.Diagram.Boxes;
            var edges=diagram.Diagram.Connections().ToLookup(e=>e.From);
            var index=boxes.ToDictionary(b=>b.Id);
            foreach(var group in boxes.GroupBy(b=>b.EndpointId)){
                if(group.Key!=null){
                    Line();
                    Line($"DEVICE  {snapshot.Nodes[group.Key].Name} | {snapshot.Nodes[group.Key].State}");
                    Line(group.Key);
                    Line("SKU: "+DeviceProfile.Sku(snapshot,group.Key));
                    foreach(var spec in snapshot.Specifications.GetValueOrDefault(group.Key)??new())
                        Line(spec.Key+": "+spec.Value);
                    if(snapshot.Offload.TryGetValue(group.Key,out var capability))Line("Media offload: "+capability);
                    Line("Windows audio engine (audiodg.exe) | host association unverified");
                }
                foreach(var box in group.OrderBy(b=>b.Y).ThenBy(b=>b.X)){
                    Line();
                    Line($"  [{box.Id}] {box.Title} | {box.Detail}");
                    if(box.Title is "SFX" or "MFX" or "EFX" && box.InventoryIds.Length==0)
                        Line("    No assignment observed");
                    foreach(var id in box.InventoryIds){
                        if(snapshot.Effects.TryGetValue(id,out var effect)){
                            Line($"    APO {effect.Name} | {effect.Form} | slot {effect.Slot}");
                            Line($"      Modes: {(effect.Modes.Length==0?"Unknown":string.Join(", ",effect.Modes))}");
                            Line($"      {effect.Runtime}");
                            Line($"      CLSID {effect.Clsid} | DLL {effect.Dll??"Unknown"}");
                            if(snapshot.Libraries.TryGetValue(id,out var file))
                                Line($"      {file.State} | {file.Architecture} | {file.Version} | {file.Publisher}");
                        }else if(snapshot.Nodes.TryGetValue(id,out var node)){
                            Line($"    {node.Kind} ID: {id}");
                            if(node.Kind is "Endpoint" or "Session")Meter(id);
                        }
                    }
                    foreach(var edge in edges[box.Id]){
                        var target=index[edge.To];
                        Line($"    → [{target.Id}] {target.Title} | {edge.Path} | {edge.Evidence}");
                    }
                }
            }
            if(!synthetic)foreach(var finding in diagram.FormatFindings)Line("  "+finding);
        }
        Section(example?"SYNTHETIC EXAMPLE — exclude from diagnosis":"RENDER / PLAYBACK",render,example);
        Section("CAPTURE",capture,false);
        Line();
        Line("=== SYSTEM INVENTORY / FINDINGS ===");
        foreach(var issue in snapshot.Problems)Line(issue);
        foreach(var finding in snapshot.Diagnostics)
            Line($"{finding.Severity} {finding.Rule} | {finding.Device} | {finding.Component} | {finding.Evidence} | {finding.NextCheck}");
        Line();
        Line("=== VENDOR EVIDENCE ===");
        foreach(var item in VendorEvidence.Lines(snapshot.Vendor).Distinct())Line(item);
        return text.ToString();
    }
}
