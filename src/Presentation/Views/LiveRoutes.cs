using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AudioInspector;
internal sealed class LiveRoutes : ScrollViewer {
    readonly StackPanel rows=new(){Margin=new Thickness(22)};
    readonly Dictionary<string,(StackPanel panel,TextBlock route,ProgressBar meter,TextBlock reading)> cards=new();
    readonly Dictionary<int,string> names=new();
    readonly TextBlock clock=new(){Foreground=Brushes.LightSteelBlue,Margin=new Thickness(0,0,0,12)};
    public event Action<Dictionary<string,Signal>>? Sampled;
    public LiveRoutes(){
        Background=Brushes.Black;Content=rows;rows.Children.Add(clock);clock.Text="Connecting to Windows Core Audio…";
    }
    string Owner(string raw){
        if(!int.TryParse(raw,out int pid))return "Process unavailable";
        if(pid==0)return "System sounds";
        if(names.TryGetValue(pid,out var name))return name;
        try {using var p=Process.GetProcessById(pid);name=p.ProcessName+" ("+pid+")";}
        catch(Exception e) when(e is ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException){name="PID "+pid;}
        return names[pid]=name;
    }
    internal void Paint(RouteFrame sample,bool includeInactive=false){
        if(sample.RefreshOwners)names.Clear();
        var frame=sample.Routes;
        var gaps=sample.Gaps;
        var seen=new HashSet<string>();
        var levels=new Dictionary<string,Signal>();
        foreach(var f in frame){
            bool aggregate=f.SessionId.Length==0;
            if(!aggregate&&!includeInactive&&f.State is ("Inactive" or "Expired"))continue;
            string key=f.EndpointId+"\t"+f.SessionId;
            seen.Add(key);
            if(!cards.TryGetValue(key,out var card)){
                card=(new StackPanel{Margin=new Thickness(aggregate?0:26,8,0,12)},new TextBlock{Foreground=Brushes.White,FontSize=17,TextWrapping=TextWrapping.Wrap},
                    new ProgressBar{Minimum=0,Maximum=1,Height=5,Foreground=Brushes.MediumSeaGreen,Background=Brushes.DarkSlateGray,Margin=new Thickness(0,7,0,5)},
                    new TextBlock{Foreground=Brushes.LightSteelBlue});
                card.panel.Children.Add(card.route);card.panel.Children.Add(card.meter);card.panel.Children.Add(card.reading);
                rows.Children.Add(card.panel);cards.Add(key,card);
            }
            string owner=aggregate?"All playback sessions":Owner(f.OwnerPid);
            string session=aggregate?"": " → "+f.Association+" → ";
            card.route.Text=f.Signal.Direction=="Playback" ? owner+(aggregate?" → ":session)+f.EndpointName :
                f.EndpointName+(aggregate?" → Capture clients":session+owner);
            card.panel.ToolTip=string.Join("\n",new[]{f.EndpointId,f.SessionId,f.State}.Where(t=>t.Length>0));
            var peak=f.Signal.Peak.GetValueOrDefault();
            var measured=f.Signal.Peak.HasValue;
            levels[aggregate?f.EndpointId:"session:"+f.SessionId]=f.Signal;
            card.meter.Value=measured?peak:0;
            card.reading.Text=f.Signal.Direction+" · "+(aggregate?"Endpoint peak":"Session peak · "+f.State)+" · "+
                (measured?(peak>0?$"{20*Math.Log10(peak):F1} dBFS":"Silent sample"):"Meter unavailable ("+f.MeterStatus+")");
        }
        foreach(var key in cards.Keys.Where(k=>!seen.Contains(k)).ToArray()){rows.Children.Remove(cards[key].panel);cards.Remove(key);}
        Sampled?.Invoke(levels);
        clock.Text=$"Live · {DateTime.Now:HH:mm:ss.fff}   |   "+(frame.Count==0?"No observable active endpoints":"Signal sampled every 250 ms")+"\n"+string.Join("\n",gaps);
    }
    public void Disconnected(string reason){Sampled?.Invoke(new());cards.Clear();rows.Children.Clear();rows.Children.Add(clock);clock.Text=reason;}
}




