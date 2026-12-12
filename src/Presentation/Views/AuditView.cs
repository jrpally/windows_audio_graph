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
    readonly TextBox expected=new(){Width=155,Margin=new Thickness(4),Padding=new Thickness(4)};
    readonly TextBlock verdict=new(){Foreground=Brushes.LightSteelBlue,Margin=new Thickness(8),TextWrapping=TextWrapping.Wrap};
    readonly TabControl pages=new();
    readonly DataGrid effects=new(),routes=new(),findings=new(),timeline=new(),comparison=new(),vendors=new();
    readonly List<Change> history=new();
    Snapshot? latest,baseline;
    List<EffectRow> effectRows=[];
    List<RouteRow> routeRows=[];
    List<Change> differences=[];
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
            if(e.PropertyName=="Id")e.Cancel=true;
            else if(e.Column is DataGridTextColumn column){
                var style=new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(TextBlock.MarginProperty,new Thickness(6)));
                style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
                style.Setters.Add(new Setter(ToolTipProperty,new System.Windows.Data.Binding(e.PropertyName)));
                column.ElementStyle=style;
            }
        };
        table.MouseDoubleClick+=(_,_)=>Open();
        pages.Items.Add(new TabItem{Header=name,Content=table});
    }

    void Open(){
        var selected=((pages.SelectedItem as TabItem)?.Content as DataGrid)?.SelectedItem;
        string? id=selected switch{EffectRow e=>e.Id,Finding f=>f.Id,RouteRow r=>r.Id,_=>null};
        if(id!=null)Inspect?.Invoke(id);
        else if(selected!=null)MessageBox.Show(Window.GetWindow(this),selected.ToString(),"Observation");
    }

    public void Update(Snapshot sample,Dictionary<string,Signal> meters,AudioEvents trace){
        if(latest!=null){
            history.InsertRange(0,AuditHistory.Compare(latest,sample));
            if(history.Count>500)history.RemoveRange(500,history.Count-500);
        }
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
        verdict.Text=latest!=null && devices.SelectedValue is string id && expected.Text.Trim().Length>0
            ? EffectAudit.Expected(latest,id,expected.Text.Trim()) : "";
    }

    void Refresh(){
        if(latest==null)return;
        void Bind<T>(DataGrid table,IEnumerable<T> rows){
            var previous=table.SelectedItem;
            var data=rows.Where(r=>r!.ToString()!.Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            table.ItemsSource=data;
            table.SelectedItem=data.FirstOrDefault(r=>Equals(r,previous));
        }
        Bind(effects,effectRows);
        Bind(routes,routeRows);
        Bind(findings,latest.Diagnostics.OrderBy(f=>f.Severity=="Error"?0:f.Severity=="Warning"?1:2));
        Bind(timeline,history);
        Bind(comparison,differences);
        Bind(vendors,latest.VendorComponents.Distinct().Select(v=>new{Observation=v}));
        string reference=baseline==null?"Set a baseline to compare subsequent samples":$"Baseline {baseline.FinishedUtc:HH:mm:ss} UTC · {differences.Count} changes";
        status.Text=$"{latest.FinishedUtc:HH:mm:ss} UTC · {effectRows.Count} assignments · {latest.Diagnostics.Count} checks flagged · {reference}\nInventory sampled every ~3 seconds. DLL presence alone cannot confirm APO execution.";
    }

    internal object Export()=>new{Expected=expected.Text,Endpoint=devices.SelectedValue,Result=verdict.Text,Routes=routeRows.ToArray(),Baseline=baseline,Changes=differences,Timeline=history.ToArray()};

    void Save(){
        if(latest==null)return;
        var report=new{Expected=expected.Text,Endpoint=devices.SelectedValue,Result=verdict.Text,Inventory=latest,Routes=routeRows.ToArray(),Baseline=baseline,Changes=differences,Timeline=history.ToArray()};
        var exported=latest.Vendor;
        var json=JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true});
        var dialog=new SaveFileDialog{FileName=$"AudioQA-{DateTime.Now:yyyyMMdd-HHmmss}.json",Filter="JSON report|*.json"};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        try{
            SnapshotExport.Save(dialog.FileName,json);
            ReportSaved?.Invoke(exported);
        }
        catch(Exception e){MessageBox.Show(e.Message,"Report export failed");}
    }
}
