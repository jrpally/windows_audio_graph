using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AudioInspector;
internal record Signal(string Direction,double? Peak,int Channels,uint Mask,int Rate,string Source,string Spatial,double[] Peaks);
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
        if(pid==0)return "System / PID 0";
        if(names.TryGetValue(pid,out var name))return name;
        try {using var p=Process.GetProcessById(pid);name=p.ProcessName+" ("+pid+")";}
        catch(Exception e) when(e is ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException){name="PID "+pid;}
        return names[pid]=name;
    }
    void Paint(List<string[]> frame,List<string> gaps){
        var seen=new HashSet<string>();
        var levels=new Dictionary<string,Signal>();
        foreach(var f in frame){
            bool aggregate=f[4].Length==0;
            string key=f[1]+"\t"+f[4];
            seen.Add(key);
            if(!cards.TryGetValue(key,out var card)){
                card=(new StackPanel{Margin=new Thickness(aggregate?0:26,8,0,12)},new TextBlock{Foreground=Brushes.White,FontSize=17,TextWrapping=TextWrapping.Wrap},
                    new ProgressBar{Minimum=0,Maximum=1,Height=5,Foreground=Brushes.MediumSeaGreen,Background=Brushes.DarkSlateGray,Margin=new Thickness(0,7,0,5)},
                    new TextBlock{Foreground=Brushes.LightSteelBlue});
                card.panel.Children.Add(card.route);card.panel.Children.Add(card.meter);card.panel.Children.Add(card.reading);
                rows.Children.Add(card.panel);cards.Add(key,card);
            }
            string owner=aggregate?"All playback sessions":Owner(f[5]);
            string session=aggregate?"": " → "+f[7]+" → ";
            card.route.Text=f[3]=="Playback" ? owner+(aggregate?" → ":session)+f[2] :
                f[2]+(aggregate?" → Capture clients":session+owner);
            card.panel.ToolTip=string.Join("\n",new[]{f[1],f[4],f[6]}.Where(t=>t.Length>0));
            bool measured=double.TryParse(f[8],NumberStyles.Float,CultureInfo.InvariantCulture,out double peak);
            levels[aggregate?f[1]:"session:"+f[4]]=new Signal(f[3],measured?peak:null,int.Parse(f[10]),uint.Parse(f[11]),int.Parse(f[12]),f[13],f[14],
                f[15].Split(',',StringSplitOptions.RemoveEmptyEntries).Select(x=>double.Parse(x,CultureInfo.InvariantCulture)).ToArray());
            card.meter.Value=measured?peak:0;
            card.reading.Text=f[3]+" · "+(aggregate?"Endpoint peak":"Session peak · "+f[6])+" · "+
                (measured?(peak>0?$"{20*Math.Log10(peak):F1} dBFS":"Silent sample"):"Meter unavailable ("+f[9]+")");
        }
        foreach(var key in cards.Keys.Where(k=>!seen.Contains(k)).ToArray()){rows.Children.Remove(cards[key].panel);cards.Remove(key);}
        Sampled?.Invoke(levels);
        clock.Text=$"Live · {DateTime.Now:HH:mm:ss.fff}   |   "+(frame.Count==0?"No observable active endpoints":"Signal sampled every 250 ms")+"\n"+string.Join("\n",gaps);
    }
    public async Task Watch(Func<bool> frozen,CancellationToken cancel){
        using var p=new Process{StartInfo=new(Path.Combine(AppContext.BaseDirectory,"collector.exe"),"--monitor"){
            RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,UseShellExecute=false,CreateNoWindow=true}};
        p.Start();
        try{
            var frame=new List<string[]>();var gaps=new List<string>();int ticks=0;
            while(await p.StandardOutput.ReadLineAsync(cancel) is string line){
                var fields=line.Split('\t').Select(Uri.UnescapeDataString).ToArray();
                if(fields[0]=="error")gaps.Add(string.Join(" · ",fields.Skip(1)));
                else if(fields[0]=="route"&&fields.Length==16)frame.Add(fields);
                else if(fields[0]=="frame"){
                    if(ticks%8==0)names.Clear();
                    if(!frozen())Paint(frame,gaps);
                    frame.Clear();if(++ticks%8==0)gaps.Clear();
                }
            }
            if(!cancel.IsCancellationRequested)throw new IOException("Live collector disconnected.");
        }finally{if(!p.HasExited)p.Kill();}
    }
    public void Disconnected(string reason){Sampled?.Invoke(new());cards.Clear();rows.Children.Clear();rows.Children.Add(clock);clock.Text=reason;}
}


