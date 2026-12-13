using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace AudioInspector;

internal record EffectRow(string Device,string Stage,string Path,string Effect,string File,string Host,string Modes,
    string Version,string Architecture,string Publisher,int Slot,string ClassId,string Id);
internal record RouteRow(string Device,string Application,string Session,string Signal,string Stream,string DeviceMix,
    string Mode,string Sharing,string Offload,string Evidence,string Id);

internal sealed class AuditView : DockPanel {
    readonly TextBox search=new(){Width=175,Margin=new Thickness(5),Padding=new Thickness(4)};
    readonly TextBlock status=new(){Foreground=Brushes.LightSteelBlue,Margin=new Thickness(8),TextWrapping=TextWrapping.Wrap};
    readonly ComboBox devices=new(){Width=240,Margin=new Thickness(4),DisplayMemberPath="Name",SelectedValuePath="Id"};
    readonly ComboBox expectedFx=new(){ItemsSource=new[]{"Any","Enabled","Disabled"},SelectedIndex=0,Margin=new Thickness(4),MinWidth=95,ToolTip="Test expectation only. This does not change Windows settings."};
    readonly TextBox expected=new(){Width=155,Margin=new Thickness(4),Padding=new Thickness(4)};
    readonly TextBlock verdict=new(){Foreground=Brushes.LightSteelBlue,Margin=new Thickness(8),TextWrapping=TextWrapping.Wrap};
    readonly TabControl pages=new();
    readonly DataGrid effects=new(),routes=new(),findings=new(),timeline=new(),comparison=new(),vendors=new();
    readonly List<Change> history=new();
    readonly Dictionary<string,string> deviceStates=new();
    Dictionary<string,string> formats=new();
    readonly DataGrid inventory=new();
    Snapshot? latest,baseline;
    List<EffectRow> effectRows=[];
    List<RouteRow> routeRows=[];
    List<Change> differences=[];
    internal event Action<Snapshot,Snapshot,Change[]>? Changed;
    public event Action<string>? Inspect;
    public event Action<VendorSample>? ReportSaved;

    public AuditView(){
        Background=Brushes.Black;
        var tools=new WrapPanel();
        SetDock(tools,Dock.Top);
        Children.Add(tools);
        tools.Children.Add(new TextBlock{Text="Filter",Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center});
        tools.Children.Add(search);
        void ActionButton(string name,Action action){
            var button=new Button{Content=name,Margin=new Thickness(4),Padding=new Thickness(9,3,9,3)};
            button.Click+=(_,_)=>action();
            tools.Children.Add(button);
        }
        ActionButton("Inspect selected",Open);
        ActionButton("Set baseline",()=>{
            if(latest==null)return;
            baseline=latest;
            differences.Clear();
            Refresh();
        });
        ActionButton("Save QA report",Save);
        var expectation=new WrapPanel();
        SetDock(expectation,Dock.Top);
        Children.Add(expectation);
        expectation.Children.Add(devices);
        expectation.Children.Add(new TextBlock{Text="Expected effect or vendor",Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center});
        expectation.Children.Add(expected);
        expectation.Children.Add(new TextBlock{Text="Expected enhancements",VerticalAlignment=VerticalAlignment.Center,Foreground=Brushes.White});
        expectation.Children.Add(expectedFx);
        expectedFx.SelectionChanged+=(_,_)=>CheckExpected();
        expected.TextChanged+=(_,_)=>CheckExpected();
        devices.SelectionChanged+=(_,_)=>CheckExpected();
        SetDock(verdict,Dock.Top);
        Children.Add(verdict);
        SetDock(status,Dock.Top);
        Children.Add(status);
        Children.Add(pages);
        AddPage("APO Explorer",effects);
        AddPage("Session paths",routes);
        AddPage("Effect checks",findings);
        AddPage("Devices",inventory);
        AddPage("Timeline",timeline);

        AddPage("Compare",comparison);
        AddPage("Vendor evidence",vendors);
        search.TextChanged+=(_,_)=>Refresh();
    }

    void AddPage(string name,DataGrid table){
        table.IsReadOnly=true;
        table.SelectionMode=DataGridSelectionMode.Single;
        table.Background=Brushes.Black;
        table.RowBackground=new SolidColorBrush(Color.FromRgb(10,18,29));
        table.AlternatingRowBackground=new SolidColorBrush(Color.FromRgb(20,29,39));
        table.Foreground=Brushes.White;
        table.ColumnHeaderStyle=new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)){
            Setters={new Setter(Control.ForegroundProperty,Brushes.Black),new Setter(Control.PaddingProperty,new Thickness(6))}
        };
        table.GridLinesVisibility=DataGridGridLinesVisibility.Horizontal;
        table.HorizontalGridLinesBrush=Brushes.DarkSlateGray;
        table.HeadersVisibility=DataGridHeadersVisibility.Column;
        table.RowHeight=32;
        table.MaxColumnWidth=500;
        table.AutoGeneratingColumn+=(_,e)=>{
            if(e.PropertyName is "Id" or "Details")e.Cancel=true;
            else if(e.Column is DataGridTextColumn column){
                var style=new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(TextBlock.MarginProperty,new Thickness(6)));
                style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
                style.Setters.Add(new Setter(ToolTipProperty,new System.Windows.Data.Binding(e.PropertyName)));
                column.ElementStyle=style;
            }
        };
        if(table==timeline || table==comparison){
            table.AutoGeneratedColumns+=(_,_)=>{
                var summary=table.Columns.FirstOrDefault(c=>c.SortMemberPath=="Summary");
                if(summary==null)return;
                summary.Header="What happened";
                summary.DisplayIndex=1;
                table.Columns.First(c=>c.SortMemberPath=="TimeUtc").Header="Time (UTC)";
            };
        }
        table.MouseDoubleClick+=(_,_)=>Open();
        pages.Items.Add(new TabItem{Header=name,Content=table});
    }

    void Open(){
        var selected=((pages.SelectedItem as TabItem)?.Content as DataGrid)?.SelectedItem;
        if(selected is Change entry){
            var box=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                Background=Brushes.Black,Foreground=Brushes.White,Padding=new Thickness(16),FontSize=15,
                Text=$"{entry.Summary}\n\n{entry.TimeUtc:yyyy-MM-dd HH:mm:ss.fff} UTC\n{entry.Device}\n{entry.Component}\n\n{entry.Property}\nBefore: {entry.Before}\nAfter: {entry.After}\n\n{entry.Details}"};
            if(Window.GetWindow(this) is Window owner)
                InspectorDialog.Present(owner,DetailKind.Event,"Event details",box,680,510);
            return;
        }
        string? id=selected switch{DeviceRow d=>d.Id,EffectRow e=>e.Id,Finding f=>f.Id,RouteRow r=>r.Id,_=>null};
        if(id!=null)Inspect?.Invoke(id);
        else if(selected!=null)MessageBox.Show(Window.GetWindow(this),selected.ToString(),"Observation");
    }

    internal record DeviceRow(string Device,string State,string Direction,string SKU,int Effects,string Specs,string Id);
    internal void ShowTimeline()=>pages.SelectedItem=pages.Items.OfType<TabItem>().Single(t=>t.Content==timeline);
    internal void SessionChanged(string id,string endpoint,string before,string after){
        var device=latest?.Nodes.GetValueOrDefault(endpoint)?.Name??endpoint;
        var owner=latest?.Edges.FirstOrDefault(e=>e.To==id)?.From;
        var app=owner==null?"Audio session":latest?.Nodes.GetValueOrDefault(owner)?.Name??owner;
        history.Insert(0,new(DateTime.UtcNow,device,app,"Session "+after.ToLowerInvariant(),before,after,id));
        Trim();
        Refresh();
    }
    internal void Register(EndpointNotice[] notices){
        foreach(var n in notices){
            var name=latest?.Nodes.GetValueOrDefault(n.Id)?.Name??(n.Id.Length==0?"No default device":n.Id);
            var prior=deviceStates.GetValueOrDefault(n.Id);
            string action=n.Action;
            string detail=n.Detail;
            string before="—";
            if(action=="Endpoint state"){
                detail=detail switch{"1"=>"Active","2"=>"Disabled","4"=>"Absent","8"=>"Unplugged",_=>"Unknown"};
                before=prior??"Unknown";
                action=DeviceProfile.Transition(prior,detail);
                deviceStates[n.Id]=detail;
            }
            if(action=="Endpoint removed")deviceStates.Remove(n.Id);
            string profile=action=="Endpoint removed" && latest?.Nodes.ContainsKey(n.Id)==true
                ? DeviceProfile.Describe(latest,n.Id):n.Id;
            history.Insert(0,new(n.TimeUtc,name,"Windows notification",action,before,detail.Length==0?n.Id:detail,profile));
        }
        Trim();
        if(notices.Length>0)Refresh();
    }
    void Trim(){
        if(history.Count>2000)history.RemoveRange(2000,history.Count-2000);
    }

    public void Update(Snapshot sample,Dictionary<string,Signal> meters,AudioEvents trace){
        for(int i=0;i<history.Count;i++){
            var entry=history[i];
            if(entry.Component=="Windows notification" && sample.Directions.ContainsKey(entry.Details)
                && sample.Nodes.TryGetValue(entry.Details,out var observed)){
                var description=DeviceProfile.Describe(sample,entry.Details);
                if(meters.TryGetValue(entry.Details,out var meter))
                    description+=$"\nDevice mix: {ChannelPanel.Layout(meter.Channels,meter.Mask)} · {meter.Rate} Hz · {meter.Spatial}";
                history[i]=entry with{Device=observed.Name,Details="First inventory after notification\n"+description};
            }
        }
        if(latest!=null){
            var changes=AuditHistory.Compare(latest,sample).ToArray();
            history.InsertRange(0,changes);
            Changed?.Invoke(latest,sample,changes);
            foreach(var finding in sample.Problems.Except(latest.Problems))
                history.Insert(0,new(sample.FinishedUtc,"Audio inventory","Diagnostics","New finding","—",finding));

        }
        var next=new Dictionary<string,string>();
        foreach(var endpoint in sample.Directions.Keys){
            if(!sample.Nodes.TryGetValue(endpoint,out var device))continue;
            deviceStates[endpoint]=device.State;
            if(!meters.TryGetValue(endpoint,out var reading))continue;
            string format=$"{ChannelPanel.Layout(reading.Channels,reading.Mask)} · {reading.Rate} Hz · {reading.Spatial}";
            next[endpoint]=format;
            if(formats.TryGetValue(endpoint,out var prior) && prior!=format)
                history.Insert(0,new(sample.FinishedUtc,device.Name,"Device mix","Format or spatial change",prior,format,DeviceProfile.Describe(sample,endpoint)));
        }
        if(latest!=null){
            foreach(var service in sample.Vendor.Services){
                var old=latest.Vendor.Services.FirstOrDefault(v=>v.Name==service.Name);
                if(old!=null && (old.State!=service.State || old.Pid!=service.Pid))history.Insert(0,new(sample.FinishedUtc,service.Name,"Related service","State or PID",
                    $"{old.State} {old.Pid}",$"{service.State} {service.Pid}"));
            }
        }
        formats=next;
        Trim();
        latest=sample;
        var endpoints=sample.Nodes.Values.Where(n=>n.Kind=="Endpoint").OrderByDescending(n=>n.State=="Active").ThenBy(n=>n.Name).ToArray();
        if(devices.ItemsSource is not Node[] previous || !previous.SequenceEqual(endpoints)){
            var id=devices.SelectedValue;
            devices.ItemsSource=endpoints;
            devices.SelectedValue=id;
            if(devices.SelectedIndex<0 && endpoints.Length>0)devices.SelectedIndex=0;
        }
        CheckExpected();
        differences=baseline==null?[]:AuditHistory.Compare(baseline,sample).ToList();
        string Name(string id)=>sample.Nodes.GetValueOrDefault(id)?.Name??id;
        effectRows=sample.Effects.Select(pair=>{
            var a=pair.Value;
            var file=sample.Libraries[pair.Key];
            return new EffectRow(Name(a.Endpoint),a.Stage,a.PathType,a.Name,file.State,a.Runtime,
                a.Modes.Length==0?"Unknown · list absent":string.Join(", ",a.Modes),file.Version,file.Architecture,file.Publisher,a.Slot,a.Clsid,pair.Key);
        }).ToList();
        routeRows.Clear();
        foreach(var edge in sample.Edges.Where(e=>e.Relation=="Endpoint association")){
            var session=sample.Nodes[edge.From];
            var facts=trace.Find(edge.From[8..]);
            var signal=meters.GetValueOrDefault(edge.From);
            var device=meters.GetValueOrDefault(edge.To);
            string Known(string? value)=>string.IsNullOrWhiteSpace(value)?"Unknown":value;
            string peak=signal?.Peak is double value ? value>0?$"{20*Math.Log10(value):F1} dBFS":"Silent":"Unknown · no meter";
            string stream=facts is {Channels:>0}?ChannelPanel.Layout(facts.Channels,facts.Mask):"Stream format unavailable";
            string mix=device is {Channels:>0}?ChannelPanel.Layout(device.Channels,device.Mask):"Unknown · no mix format";
            var owners=sample.Edges.Where(e=>e.To==edge.From).Select(e=>Name(e.From));
            routeRows.Add(new(Name(edge.To),string.Join(", ",owners.DefaultIfEmpty("Unknown owner")),session.State,peak,stream,mix,
                Known(facts?.Mode),Known(facts?.Share),Known(facts?.Offload),facts==null?trace.Status:"Correlated event · missing fields unknown",edge.From));
        }
        Refresh();
    }

    void CheckExpected(){
        if(latest==null || devices.SelectedValue is not string id){verdict.Text="";return;}
        verdict.Text=Enhancements.Guidance(latest,id,expectedFx.SelectedItem as string??"Any")+
            (expected.Text.Trim().Length>0?"\n"+EffectAudit.Expected(latest,id,expected.Text.Trim()):"");
    }

    void Refresh(){
        if(latest==null)return;
        void Bind<T>(DataGrid table,IEnumerable<T> rows){
            var previous=table.SelectedItem;
            var data=rows.Where(r=>r!.ToString()!.Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            table.ItemsSource=data;
            table.SelectedItem=data.FirstOrDefault(r=>Equals(r,previous));
        }
        Bind(inventory,latest.Nodes.Values.Where(n=>n.Kind=="Endpoint").Select(n=>new DeviceRow(n.Name,n.State,
            latest.Directions.GetValueOrDefault(n.Id,"Unknown"),DeviceProfile.Sku(latest,n.Id),
            latest.Effects.Values.Count(a=>a.Endpoint==n.Id),DeviceProfile.Describe(latest,n.Id),n.Id)));
        Bind(effects,effectRows);
        Bind(routes,routeRows);
        Bind(findings,latest.Diagnostics.OrderBy(f=>f.Severity=="Error"?0:f.Severity=="Warning"?1:2));
        Bind(timeline,history.OrderByDescending(c=>c.TimeUtc));
        Bind(comparison,differences);
        Bind(vendors,latest.VendorComponents.Distinct().Select(v=>new{Observation=v}));
        string reference=baseline==null?"Set a baseline to compare subsequent samples":$"Baseline {baseline.FinishedUtc:HH:mm:ss} UTC · {differences.Count} changes";
        status.Text=$"{latest.FinishedUtc:HH:mm:ss} UTC · {history.Count} events · {effectRows.Count} assignments · {latest.Diagnostics.Count} checks flagged · {reference}\nInventory sampled every ~3 seconds. DLL presence alone cannot confirm APO execution.";
    }

    internal object Export()=>new{Expected=expected.Text,ExpectedEnhancements=expectedFx.SelectedItem,Endpoint=devices.SelectedValue,Result=verdict.Text,Routes=routeRows.ToArray(),Baseline=baseline,Changes=differences,Timeline=history.ToArray()};

    void Save(){
        if(latest==null)return;
        var report=new{Expected=expected.Text,ExpectedEnhancements=expectedFx.SelectedItem,Endpoint=devices.SelectedValue,Result=verdict.Text,Inventory=latest,Routes=routeRows.ToArray(),Baseline=baseline,Changes=differences,Timeline=history.ToArray()};
        var exported=latest.Vendor;
        var json=JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true});
        var dialog=new SaveFileDialog{FileName=$"AudioQA-{DateTime.Now:yyyyMMdd-HHmmss}.json",Filter="JSON report|*.json"};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        try{
            SnapshotExport.Save(dialog.FileName,json);
            ReportSaved?.Invoke(exported);
        }
        catch(Exception e){MessageBox.Show(Window.GetWindow(this),e.Message,"Report export failed");}
    }
}
