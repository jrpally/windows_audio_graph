using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AudioInspector;

internal sealed class VendorPanel : Grid {
    readonly StackPanel body=new(){Margin=new Thickness(12)};
    readonly string endpoint;
    readonly HashSet<string> expanded;
    public VendorPanel(string id,double width,HashSet<string>? state=null){
        expanded=state??new();
        endpoint=id;
        Width=width;
        Children.Add(new Rectangle{Stroke=Brushes.SlateGray,StrokeDashArray=new DoubleCollection{5,4},RadiusX=10,RadiusY=10});
        Children.Add(body);
    }

    public void Show(VendorSample sample){
        var lines=sample.Relations.Where(r=>r.Endpoint==""||r.Endpoint==endpoint).Select(r=>r.Text).ToList();
        if(sample.VirtualEvidence.TryGetValue(endpoint,out var device))lines.Insert(0,device);
        lines.AddRange(sample.Services.Where(s=>sample.Related(endpoint,s.Name)).Select(s=>$"{s.Name} · {s.State} · PID {s.Pid} · {s.Version}"));
        lines.AddRange(sample.Errors.Distinct());
        if(sample.ServiceError!=null)lines.Add(sample.ServiceError);
        if(sample.AccessDenied)lines.Add("Access denied for one or more sections. Read access will not be retried.");
        var gaps=sample.Coverage.Values.Where(x=>x!="Checked").ToArray();
        if(gaps.Length>0)lines.Add(gaps.Contains("holders: unknown (run as Administrator)")?"holders: unknown (run as Administrator)":$"Holders unknown for {gaps.Length} processes · access restricted or process exited");
        if(sample.LastExportSections!=null&&sample.Errors.Count==0){
            lines.AddRange(sample.AddedSinceExport!.Where(n=>sample.Related(endpoint,n)).Select(n=>"+ Since export · "+n));
            lines.AddRange(sample.RemovedSinceExport!.Where(n=>sample.Related(endpoint,n)).Select(n=>"- Since export · "+n));
        }
        lines.AddRange(sample.Changes.Where(c=>sample.Related(endpoint,c.Section)).Take(6).Select(c=>$"{c.TimeUtc:HH:mm:ss} UTC · {c.Action} · {c.Section}"));
        body.Children.Clear();
        TextBlock Text(string text,Brush color)=>new(){Text=text,Foreground=color,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(3)};
        body.Children.Add(Text("Related components · outside the audio flow",Brushes.White));
        foreach(var row in sample.Features.Where(r=>r.Endpoint==null||r.Endpoint==endpoint)){
            string key=endpoint+"|"+row.Label;
            var content=new StackPanel();
            var header=new WrapPanel{MaxWidth=Math.Max(200,Width-72)};
            var title=Text(row.Label+" · "+row.Status,Brushes.White);
            title.MaxWidth=header.MaxWidth-8;
            header.Children.Add(title);
            foreach(var check in row.Checks){
                var color=check.Met switch{true=>Brushes.MediumSeaGreen,false=>Brushes.Salmon,_=>Brushes.Silver};
                var line=$"{(check.Met switch{true=>"Met",false=>"Not met",_=>"Unknown"})} · {check.Item} · {check.Reason} ({row.Confidence})";
                var dot=Text("●",color);dot.ToolTip=line;
                header.Children.Add(dot);
                content.Children.Add(Text(line,color));
            }
            var control=new Expander{Header=header,Foreground=Brushes.White,Content=content,IsExpanded=expanded.Contains(key)};
            control.Expanded+=(_,_)=>expanded.Add(key);
            control.Collapsed+=(_,_)=>expanded.Remove(key);
            body.Children.Add(control);
        }
        foreach(var line in lines.Distinct())body.Children.Add(Text(line,Brushes.LightSteelBlue));
    }
}