using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AudioInspector;

internal sealed class HostHandles {
    internal record Row(int Pid,string Type,string Name,string OtherHolders);
    internal readonly Row[] Rows;
    internal readonly string Coverage;
    internal readonly string Preview;
    internal readonly string Title;
    readonly DateTime sampled;
    internal HostHandles(VendorSample v){
        sampled=v.TimeUtc;
        var owners=v.Handles.ToLookup(h=>(h.Type,h.Name));
        Rows=v.Handles.Where(h=>Profiles.Exe("audiodg",h.Process)).Select(h=>new Row(h.Pid,h.Type,h.Name,
            string.Join(", ",owners[(h.Type,h.Name)].Where(o=>o.Pid!=h.Pid).Select(o=>$"{o.Process} PID {o.Pid}").Distinct())))
            .Distinct().OrderByDescending(r=>r.OtherHolders.Length>0).ThenBy(r=>r.Pid).ThenBy(r=>r.Name).ToArray();
        var ids=v.Tree.Where(p=>Profiles.Exe("audiodg",p.Name)).Select(p=>p.Pid).Concat(Rows.Select(r=>r.Pid))
            .Concat(v.Modules.Select(m=>m.Pid).Where(pid=>pid>0)).Distinct().Order().ToArray();
        Coverage=ids.Length==0?"No audio host observed. Handle ownership unknown.":string.Join("\n",ids.Select(pid=>
            $"PID {pid} · {v.Coverage.GetValueOrDefault(pid,"coverage unknown")} · {Rows.Count(r=>r.Pid==pid)} named objects observed"));
        bool partial=!v.ProcessComplete||ids.Length==0||ids.Any(pid=>v.Coverage.GetValueOrDefault(pid)!="Checked");
        Title="audiodg.exe"+(ids.Length==1?$" · PID {ids[0]}":ids.Length>1?$" · {ids.Length} hosts":"")+" · schematic · endpoint binding unknown";
        Preview=Rows.FirstOrDefault() is Row first?$"PID {first.Pid} · {first.Type} · {first.Name}"+(first.OtherHolders.Length>0?" · also held by "+first.OtherHolders:""):
            partial?"Named handles unknown · click for coverage":"No named handles observed";
        if(partial&&Rows.Length>0)Preview="Partial coverage · "+Preview;
    }

    internal void Open(Window? owner){
        var panel=new DockPanel{Margin=new Thickness(14)};
        var info=new TextBlock{Foreground=Brushes.LightSteelBlue,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10),
            Text=$"Windows audio engine · snapshot {sampled:HH:mm:ss} UTC\nThese objects are held by audio host processes across the system. Ownership cannot establish which device or stream used them.\n"+Coverage};
        var search=new TextBox{Padding=new Thickness(6),Margin=new Thickness(0,0,0,8),ToolTip="Filter by PID, object type, name or other holder"};
        var results=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Background=Brushes.Black,Foreground=Brushes.White,Padding=new Thickness(10),FontSize=14};
        foreach(var item in new FrameworkElement[]{info,search,results}){DockPanel.SetDock(item,Dock.Top);panel.Children.Add(item);}
        void Filter(){
            var lines=Rows.OrderBy(r=>r.Pid).Select(r=>$"audiodg.exe · PID {r.Pid} · {r.Type}\n{r.Name}\nOther observed holders: "+(r.OtherHolders.Length>0?r.OtherHolders:"none observed"))
                .Where(line=>line.Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase));
            results.Text=string.Join("\n\n",lines.DefaultIfEmpty("No matching observations."));
        }
        search.TextChanged+=(_,_)=>Filter();
        Filter();
        new Window{Owner=owner,Title="audiodg.exe | Named handles · search by PID, type, name or holder",Background=Brushes.Black,
            Content=panel,Width=820,Height=550,WindowStartupLocation=WindowStartupLocation.CenterOwner}.Show();
    }
}
