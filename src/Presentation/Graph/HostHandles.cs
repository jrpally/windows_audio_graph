using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AudioInspector;

internal sealed class HostHandles {
    internal record Row(int Pid,string Type,string Name);
    internal readonly Row[] Rows;
    internal readonly string Coverage;
    internal readonly string Preview;
    internal readonly string Title;
    readonly DateTime sampled;
    internal HostHandles(VendorSample v){
        sampled=v.TimeUtc;
        Rows=v.Handles.Where(h=>string.Equals(h.Process,"audiodg.exe",StringComparison.OrdinalIgnoreCase))
            .Select(h=>new Row(h.Pid,h.Type,h.Name)).Distinct().OrderBy(r=>r.Pid).ThenBy(r=>r.Type).ThenBy(r=>r.Name).ToArray();
        var ids=v.Tree.Where(p=>Profiles.Exe("audiodg",p.Name)).Select(p=>p.Pid).Concat(Rows.Select(r=>r.Pid))
            .Concat(v.Modules.Select(m=>m.Pid).Where(pid=>pid>0)).Distinct().Order().ToArray();
        Coverage=ids.Length==0?"No audio host observed. Handle ownership unknown.":string.Join("\n",ids.Select(pid=>
            $"PID {pid} · {v.Coverage.GetValueOrDefault(pid,"coverage unknown")} · {Rows.Count(r=>r.Pid==pid)} named objects observed"));
        bool partial=!v.ProcessComplete||ids.Length==0||ids.Any(pid=>v.Coverage.GetValueOrDefault(pid)!="Checked");
        Title="audiodg.exe"+(ids.Length==1?$" · PID {ids[0]}":ids.Length>1?$" · {ids.Length} hosts":"");
        int sections=Rows.Count(r=>r.Type=="Section");
        Preview=partial?(Rows.Length==0?"Coverage unknown":"Partial coverage"):
            sections==1?"1 section":$"{sections} sections";
    }

    internal void Open(Window owner){
        var panel=new DockPanel{Margin=new Thickness(14)};
        var info=new TextBlock{Foreground=Brushes.LightSteelBlue,TextWrapping=TextWrapping.Wrap,
            Text=$"audiodg.exe only · snapshot {sampled:HH:mm:ss} UTC\nOne row per host and named object. Ownership alone cannot identify the endpoint or stream.\n"+Coverage};
        var search=new TextBox{Padding=new Thickness(6),Margin=new Thickness(0,8,0,8)};
        var hosts=new ComboBox{MinWidth=160,ToolTip="Filter by audiodg.exe PID"};
        hosts.Items.Add("All audiodg.exe PIDs");
        foreach(var pid in Rows.Select(r=>r.Pid).Distinct())hosts.Items.Add(pid);
        hosts.SelectedIndex=0;
        var count=new TextBlock{Foreground=Brushes.LightSteelBlue,Margin=new Thickness(12,0,0,0)};
        var filters=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,8)};
        filters.Children.Add(hosts);filters.Children.Add(count);
        var results=new DataGrid{IsReadOnly=true,AutoGenerateColumns=false,CanUserAddRows=false,SelectionMode=DataGridSelectionMode.Single,
            HeadersVisibility=DataGridHeadersVisibility.Column,GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush=Brushes.DarkSlateGray,Background=Brushes.Black,Foreground=Brushes.White,
            RowBackground=new SolidColorBrush(Color.FromRgb(8,17,27)),AlternatingRowBackground=new SolidColorBrush(Color.FromRgb(18,30,44)),
            ColumnHeaderStyle=new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)){
                Setters={new Setter(Control.ForegroundProperty,Brushes.Black),new Setter(Control.PaddingProperty,new Thickness(6))}}};
        void Column(string title,string field,DataGridLength width){
            results.Columns.Add(new DataGridTextColumn{Header=title,Binding=new System.Windows.Data.Binding(field),Width=width,
                ElementStyle=new Style(typeof(TextBlock)){Setters={new Setter(TextBlock.MarginProperty,new Thickness(6)),
                    new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap)}}});
        }
        Column("Audio PID","Pid",88);Column("Type","Type",104);
        Column("Object name","Name",new DataGridLength(1,DataGridLengthUnitType.Star));
        var details=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Height=85,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Background=Brushes.Black,Foreground=Brushes.White,Padding=new Thickness(9),Margin=new Thickness(0,8,0,0)};
        DockPanel.SetDock(details,Dock.Bottom);panel.Children.Add(details);
        foreach(var item in new FrameworkElement[]{new ScrollViewer{Content=info,MaxHeight=80,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},
            new TextBlock{Text="Search by audiodg.exe PID, object type or object name",Foreground=Brushes.White,Margin=new Thickness(0,8,0,0)},search,filters,results}){
            DockPanel.SetDock(item,Dock.Top);panel.Children.Add(item);
        }
        results.SelectionChanged+=(_,_)=>{
            if(results.SelectedItem is Row r)details.Text=$"audiodg.exe · PID {r.Pid} · {r.Type}\n{r.Name}";
        };
        void Filter(){
            var rows=Rows.Where(r=>(hosts.SelectedItem is not int pid||r.Pid==pid)&&
                $"{r.Pid} {r.Name} {r.Type}".Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            count.Text=$"{rows.Length} of {Rows.Length} rows";
            results.ItemsSource=rows;
            if(rows.Length>0)results.SelectedIndex=0;
            else details.Text="No matching observations.";
        }
        search.TextChanged+=(_,_)=>Filter();
        hosts.SelectionChanged+=(_,_)=>Filter();
        Filter();
        InspectorDialog.Present(owner,DetailKind.Handles,"audiodg.exe | Named handles",panel,940,640);
    }
}