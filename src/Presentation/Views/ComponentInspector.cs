using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text;

namespace AudioInspector;

internal sealed record InspectorField(string Label,string Value);
internal sealed record InspectorReport(string Name,string Kind,DateTime Observed,List<InspectorField> Fields,List<InspectorField> Checks,List<InspectorField> Summary,List<InspectorField> Technical){
    public static InspectorReport Create(Snapshot? snapshot,string? id,string narrative,IReadOnlyDictionary<string,Signal> meters){
        var fields=new List<InspectorField>();
        var checks=new List<InspectorField>();
        var summary=new List<InspectorField>();
        var technical=new List<InspectorField>();
        var node=id!=null?snapshot?.Nodes.GetValueOrDefault(id):null;
        var lines=narrative.Split('\n',StringSplitOptions.RemoveEmptyEntries);
        string name=node?.Name??lines.FirstOrDefault()??"Component";
        var kind=node?.Kind??"Graph stage";
        if(node!=null){
            string purpose=node.Kind switch{
                "Process" when node.Id=="pid:0"=>"Windows groups system sounds here, such as notification tones.",
                "Process"=>"This is the program that plays or records sound. Its process ID (PID) distinguishes this running copy from others.",
                "Session"=>"Windows groups related audio streams into a session. An active session can be silent. The peak meter shows whether a signal was measured.",
                "Endpoint" when snapshot?.Directions.GetValueOrDefault(node.Id)=="Capture"=>"This is the recording source, such as a microphone. Follow the arrows from here to the app receiving the sound.",
                "Endpoint"=>"This is the playback destination, such as headphones or speakers. The device meter shows the combined signal reaching this output.",
                _=>"Windows associates this component with the selected audio route."
            };
            fields.Add(new("What it does",purpose));
        }
        if(snapshot!=null && node!=null && snapshot.Effects.TryGetValue(node.Id,out var effect)){
            var device=snapshot.Nodes.GetValueOrDefault(effect.Endpoint)?.Name??"the selected device";
            var stage=effect.Stage switch{
                "SFX" or "LFX"=>"individual streams",
                "MFX"=>"streams that share a processing mode",
                "EFX" or "GFX"=>"the device signal",
                _=>"audio at this stage"
            };
            summary.Add(new("Where it applies",$"Windows lists {effect.Name} for {device}. It can process {stage} on the {effect.PathType.ToLowerInvariant()} path."));
            var file=System.IO.Path.GetFileName(effect.Dll)??"The plug-in library";
            var host=System.Text.RegularExpressions.Regex.Match(effect.Runtime,@"PID (\d+)");
            string process=host.Success?$" (PID {host.Groups[1].Value})":"";
            string observation=effect.Runtime switch{
                var result when result.StartsWith("Loaded")=>$"The Windows audio engine{process} had {file} loaded when sampled.",
                var result when result.StartsWith("Configured")=>$"The inspector did not see {file} in the audio engine at this sample. The effect may be idle or ineligible for this stream.",
                _=>"The inspector could not verify whether the library was loaded. "+effect.Runtime
            };
            summary.Add(new("What was observed",observation));
            summary.Add(new("Processing","Unverified. Several plug-ins can share a library. Confirming this specific effect requires a processing event tied to the stream."));
            summary.Add(new("Supported uses",effect.Modes.Length==0?"Windows supplied no mode list.":string.Join(", ",effect.Modes)+". These are configured modes. The current stream may use a different mode."));
            if(snapshot.Libraries.TryGetValue(node.Id,out var inspected) && inspected.State!="Readable")
                summary.Add(new("File check",inspected.State));
            technical.Add(new("Registration",$"{effect.Stage} · {effect.Form} · slot {effect.Slot}"));
            technical.Add(new("Class ID (CLSID)",effect.Clsid));
            technical.Add(new("DLL path",effect.Dll??"Unavailable"));
            technical.Add(new("Host observation",effect.Runtime));
            technical.Add(new("Device ID",effect.Endpoint));
            fields[0]=new("What it does","An audio processing object (APO) is a plug-in that can change sound. "+PipelineDiagram.Meaning(effect.Stage));
            fields.Add(new("How to read this","Configured means Windows lists this plug-in. Loaded means its library was seen in an audio engine process. Both observations leave actual processing unverified."));
            fields.Add(new("Device",snapshot.Nodes.GetValueOrDefault(effect.Endpoint)?.Name??effect.Endpoint));
            fields.Add(new("Host observation",effect.Runtime));
            fields.Add(new("Effect stage",effect.Stage switch{"SFX"=>"SFX · Individual stream","MFX"=>"MFX · Processing mode","EFX"=>"EFX · Endpoint mix",_=>effect.Stage}));
            fields.Add(new("Audio path",effect.PathType));
            fields.Add(new("Assignment",effect.Form));
            fields.Add(new("Supported modes",effect.Modes.Length==0?"Unknown · no list exposed":string.Join(", ",effect.Modes)));
            fields.Add(new("Library",System.IO.Path.GetFileName(effect.Dll)??"Unknown · no registration"));
            checks.Add(new("1. Endpoint assignment",$"Configured in slot {effect.Slot} on this endpoint."));
            checks.Add(new("2. Host observation",effect.Runtime));
            checks.Add(new("3. Processing","Unknown · no correlated APO initialization or processing event."));
            if(snapshot.Libraries.TryGetValue(node.Id,out var library)){
                fields.Add(new("File status",library.State));
                fields.Add(new("Architecture",library.Architecture));
                fields.Add(new("File version",library.Version));
                fields.Add(new("Publisher metadata",library.Publisher));
                fields.Add(new("Classes sharing DLL",effect.Dll==null?"Unknown":snapshot.Effects.Values.Where(a=>string.Equals(a.Dll,effect.Dll,StringComparison.OrdinalIgnoreCase)).Select(a=>a.Clsid).Distinct().Count().ToString()));
                foreach(var finding in snapshot.Diagnostics.Where(f=>f.Id==node.Id))
                    checks.Add(new(finding.Rule+" · "+finding.Severity,finding.Evidence+" "+finding.NextCheck));
            }else if(effect.Dll!=null)try{
                var version=System.Diagnostics.FileVersionInfo.GetVersionInfo(effect.Dll);
                fields.Add(new("File version",version.FileVersion??"Unknown"));
                fields.Add(new("Publisher metadata",version.CompanyName??"Unknown"));
            }catch(System.IO.IOException){fields.Add(new("File version","Unavailable · library cannot be read"));}catch(UnauthorizedAccessException){fields.Add(new("File version","Access denied"));}
            checks.Add(new("Next check",effect.PathType=="Offload"?"Verify the test stream actually uses hardware offload. Compare the same content on the software path.":"Check the test stream’s mode against the supported modes and compare the same endpoint and content with a known-good run."));
        }else if(node!=null && snapshot!=null){
            summary.Add(fields[0]);
            summary.Add(new("Windows reported",$"{node.Name} · {node.State}"));
            technical.Add(new("Component ID",node.Id));
            if(node.Kind=="Endpoint"){
                fields.Add(new("SKU",DeviceProfile.Sku(snapshot,node.Id)));
                foreach(var spec in snapshot.Specifications.GetValueOrDefault(node.Id)??new())
                    fields.Add(new(spec.Key,spec.Value));
                technical.Add(new("Device profile",DeviceProfile.Describe(snapshot,node.Id)));
            }
            fields.Add(new("Component",node.Kind));fields.Add(new("State",node.State));
            foreach(var edge in snapshot.Edges.Where(e=>e.From==node.Id||e.To==node.Id)){
                var other=snapshot.Nodes.GetValueOrDefault(edge.From==node.Id?edge.To:edge.From);
                if(other!=null)fields.Add(new(edge.Relation,other.Name));
            }
            if(meters.TryGetValue(node.Id,out var meter)){
                summary.Add(new("Signal",meter.Peak switch{
                    null=>"No meter reading was available.",
                    <=0=>"The meter showed silence at this instant. An active session can be silent.",
                    _=>$"The {meter.Direction.ToLowerInvariant()} meter detected audio at {20*Math.Log10(meter.Peak.Value):F1} dBFS. Values closer to zero indicate a stronger peak."
                }));
                fields.Add(new("Meter direction",meter.Direction));
                fields.Add(new("Peak at selection",meter.Peak is double p?(p>0?$"{20*Math.Log10(p):F1} dBFS":"Silent sample"):"Unavailable"));
                fields.Add(new("Meter channels",meter.Channels>0?meter.Channels.ToString():"Unknown"));
                if(node.Kind=="Endpoint"){
                    fields.Add(new("Device mix",ChannelPanel.Layout(meter.Channels,meter.Mask)));
                    fields.Add(new("Sample rate",meter.Rate>0?$"{meter.Rate} Hz":"Unknown"));
                    fields.Add(new("Spatial format",string.IsNullOrEmpty(meter.Spatial)?"Unknown":meter.Spatial));
                }
            }
            checks.Add(new("Observation source",node.Source));
            checks.Add(new("Next check",node.Kind=="Process"?"Select the associated session and compare its meter with the destination endpoint.":"Play a known channel-identification clip. Compare the session and endpoint meters, channel count, and route."));
        }else{
            if(name=="Audio connection")fields.Add(new("What it does","This line shows the direction sound can travel. Animation follows the linked meter. A dashed route is inferred from the layout."));
            foreach(var line in lines.Skip(1)){
                int split=line.IndexOf(": ",StringComparison.Ordinal);
                fields.Add(split>0&&split<40?new(line[..split],line[(split+2)..]):new(fields.Count==0?"What it does":"Observation",line));
            }
            checks.Add(new("Scope","Schematic stages describe the expected path. Use the connected session, effect and endpoint observations to test that path."));
        }
        if(snapshot!=null && node!=null){
            string? endpoint=snapshot.Effects.GetValueOrDefault(node.Id)?.Endpoint;
            if(node.Kind=="Process"){
                var description=SessionEvidence.Describe(snapshot,node.Id);
                fields.Add(new("Windows audio sessions",description));
                summary.Add(new("Source visibility",description));
            }
            if(node.Kind=="Session"){
                var association=snapshot.Edges.FirstOrDefault(e=>e.To==node.Id&&e.From.StartsWith("pid:"));
                fields.Add(new("PID attribution",association?.Relation??"Unknown · no process association"));
                fields.Add(new("Source visibility","This meter covers the entire Windows session. Multiple tabs or streams can share one meter."));
                technical.Add(new("Session instance ID",node.Evidence));
            }
            string? deviceId=node.Kind=="Endpoint"?node.Id:endpoint??snapshot.Edges.FirstOrDefault(e=>e.From==node.Id&&e.Relation=="Endpoint association")?.To;
            if(deviceId!=null){
                var guidance=Enhancements.Guidance(snapshot,deviceId);
                if(node.Kind!="Endpoint")fields.Add(new(Enhancements.Label,Enhancements.Read(snapshot,deviceId)));
                summary.Add(new("Shared-mode setting",guidance));
                checks.Add(new("Enhancement test",guidance));
                var spec=snapshot.Specifications.GetValueOrDefault(deviceId);
                technical.Add(new(Enhancements.Key,(spec?.GetValueOrDefault(Enhancements.Key)??"Unavailable")+" · 0 enabled, 1 disabled"));
                if(spec?.GetValueOrDefault("FxProperties Disable_SysFx") is string flag)
                    technical.Add(new("FxProperties Disable_SysFx",flag));
                if(node.Kind=="Endpoint"){
                    foreach(var level in new[]{"SFX","MFX","EFX"}){
                        var configured=snapshot.Effects.Values.Where(a=>a.Endpoint==deviceId&&(a.Stage==level||level=="SFX"&&a.Stage=="LFX"||level=="EFX"&&a.Stage=="GFX"));
                        fields.Add(new(level+" configuration",string.Join("\n",configured.Select(Enhancements.Describe).DefaultIfEmpty("No assignment observed"))));
                    }
                }
            }
            foreach(string issue in snapshot.Problems.Where(p=>p.Contains(node.Id,StringComparison.OrdinalIgnoreCase) || (endpoint!=null && p.Contains(endpoint,StringComparison.OrdinalIgnoreCase))).Distinct())
                checks.Add(new("Inventory finding",issue));
        }
        if(node==null){
            summary.AddRange(fields);
            technical.Add(new("Graph details",narrative));
        }else{
            technical.Add(new("Source",node.Source));
            technical.Add(new("Original evidence",node.Evidence));
            summary.AddRange(checks.Where(c=>c.Label=="Next check"));
        }
        return new(name,kind,snapshot?.FinishedUtc??DateTime.UtcNow,fields,checks,summary,technical);
    }
    public string CopyText()=>string.Join("\n",new[]{Name,Observed.ToString("u")}.Concat(Fields.Concat(Checks).Select(f=>f.Label+": "+f.Value)).Append("Evidence").Concat(Summary.Select(f=>f.Label+": "+f.Value)).Append("Technical details").Concat(Technical.Select(f=>f.Label+": "+f.Value)));
}

internal sealed class ComponentInspector : DockPanel {
    readonly TextBlock title=new(){FontSize=22,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap};
    readonly TextBlock time=new(){Foreground=Brushes.LightSteelBlue};
    readonly TabControl tabs=new();
    readonly TabItem overview=new(){Header="Overview"},checks=new(){Header="Diagnostic checks"},evidence=new(){Header="Evidence"},compare=new(){Header="Compare"};
    InspectorReport? current,baseline;
    public ComponentInspector(){
        Background=Brushes.Black;Margin=new Thickness(12);
        var head=new StackPanel{Margin=new Thickness(4,2,4,12)};head.Children.Add(title);head.Children.Add(time);SetDock(head,Dock.Top);Children.Add(head);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,8,0,0)};
        var pin=new Button{Content="Set comparison baseline",Padding=new Thickness(10,4,10,4)};
        pin.Click+=(_,_)=>{baseline=current;RefreshCompare();tabs.SelectedItem=compare;};
        var copy=new Button{Content="Copy report",Padding=pin.Padding,Margin=new Thickness(8,0,0,0)};
        copy.Click+=(_,_)=>{if(current!=null)try{Clipboard.SetText(current.CopyText());}catch(System.Runtime.InteropServices.ExternalException){MessageBox.Show(Window.GetWindow(this),"The clipboard is busy. Try Copy report again.");}};
        actions.Children.Add(pin);actions.Children.Add(copy);SetDock(actions,Dock.Bottom);Children.Add(actions);
        foreach(var tab in new[]{overview,checks,evidence,compare})tabs.Items.Add(tab);
        Children.Add(tabs);
    }
    static Grid Rows(IEnumerable<InspectorField> items){
        var grid=new Grid{Margin=new Thickness(12)};grid.ColumnDefinitions.Add(new(){Width=new GridLength(156)});grid.ColumnDefinitions.Add(new());
        foreach(var field in items){
            int row=grid.RowDefinitions.Count;grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var label=new TextBlock{Text=field.Label,Foreground=Brushes.LightSteelBlue,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,12,8),FontWeight=FontWeights.SemiBold};
            var value=new TextBox{Text=field.Value,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Background=Brushes.Transparent,Foreground=Brushes.White,BorderThickness=new Thickness(0),Margin=new Thickness(0,5,0,8)};
            Grid.SetRow(label,row);Grid.SetRow(value,row);Grid.SetColumn(value,1);grid.Children.Add(label);grid.Children.Add(value);
        }
        return grid;
    }
    static ScrollViewer Table(IEnumerable<InspectorField> items)=>new(){
        Background=Brushes.Black,Content=Rows(items),VerticalScrollBarVisibility=ScrollBarVisibility.Auto
    };
    static ScrollViewer EvidenceView(InspectorReport report){
        var content=new StackPanel();
        content.Children.Add(new TextBlock{Text="What the evidence tells you",FontSize=17,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,Margin=new Thickness(12,12,12,0)});
        content.Children.Add(Rows(report.Summary));
        content.Children.Add(new Expander{
            Header="Technical details and original observations",Foreground=Brushes.LightSteelBlue,
            Margin=new Thickness(8,0,8,12),Content=Rows(report.Technical),IsExpanded=false
        });
        return new ScrollViewer{Content=content,Background=Brushes.Black,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
    public void ShowReport(InspectorReport report){
        current=report;title.Text=report.Name;time.Text=$"{report.Kind}    ·    Inventory {report.Observed:u}";
        overview.Content=Table(report.Fields);checks.Content=Table(report.Checks);
        evidence.Content=EvidenceView(report);
        RefreshCompare();tabs.SelectedItem=overview;
    }
    void RefreshCompare(){
        if(current==null)return;
        if(baseline==null){compare.Content=Table([new("Baseline","Select a known-good component and choose Set comparison baseline. Then select the component to compare.")]);return;}
        var rows=new List<InspectorField>{new("Baseline",baseline.Name+" · "+baseline.Observed.ToString("u")),new("Selection",current.Name)};
        if(baseline.Kind!=current.Kind)rows.Add(new("Comparison","Select a component of the same kind for a field comparison."));
        else{
            var left=baseline.Fields.Concat(baseline.Checks).ToLookup(f=>f.Label,f=>f.Value);
            var right=current.Fields.Concat(current.Checks).ToLookup(f=>f.Label,f=>f.Value);
            foreach(string key in left.Select(g=>g.Key).Union(right.Select(g=>g.Key))){
                var a=string.Join(", ",left[key].Order());var b=string.Join(", ",right[key].Order());
                if(a!=b)rows.Add(new(key,$"Baseline: {(a.Length==0?"Absent":a)}\nSelected: {(b.Length==0?"Absent":b)}"));
            }
            if(rows.Count==2)rows.Add(new("Result","No differences in the displayed diagnostic fields."));
        }
        compare.Content=Table(rows);
    }
}

