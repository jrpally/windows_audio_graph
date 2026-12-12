using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AudioInspector;
internal sealed class ChannelPanel : StackPanel {
    readonly TextBlock format=new(){Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap};
    readonly TextBlock spatial=new(){Foreground=Brushes.LightSteelBlue,TextWrapping=TextWrapping.Wrap};
    readonly StackPanel channels=new();
    readonly List<(TextBlock label,ProgressBar meter)> rows=new();
    static readonly string[] Speakers=["FL","FR","FC","LFE","BL","BR","FLC","FRC","BC","SL","SR","TC","TFL","TFC","TFR","TBL","TBC","TBR"];
    static readonly string[] Positions=["Front left","Front right","Front center","Low-frequency effects","Back left (left rear)","Back right (right rear)","Front left of center","Front right of center","Back center","Side left","Side right","Top center","Top front left","Top front center","Top front right","Top back left","Top back center","Top back right"];
    internal static string Layout(int count,uint mask)=>(count,mask) switch{
        (1,4)=>"Mono",(2,3)=>"Stereo",(4,0x33)=>"Quad",(6,0x3f)=>"5.1 rear",(6,0x60f)=>"5.1 side",
        (8,0x63f)=>"7.1 surround",(8,0xff)=>"7.1 wide",(8,0x560f)=>"5.1.2",(12,0x2d63f)=>"7.1.4",
        _=>count>0?count+" channels":"Layout unavailable"};
    internal static string[] Names(int count,uint mask){
        if(BitOperations.PopCount(mask)!=count || (mask>>Speakers.Length)!=0)
            return Enumerable.Range(1,count).Select(i=>"Ch "+i).ToArray();
        return Speakers.Where((_,i)=>(mask&(1u<<i))!=0).ToArray();
    }
    readonly bool streamPanel;
    public StreamFacts? Facts { get; set; }
    public string Reason { get; set; }="no correlated stream event";
    public ChannelPanel(bool stream=false){streamPanel=stream;Width=310;Children.Add(format);Children.Add(spatial);Children.Add(channels);}
    internal static string[] SessionNames(int count,uint mask){
        if(mask!=0)return Names(count,mask);
        return count switch{
            1=>["M"],2=>["FL","FR"],4=>["FL","FR","BL","BR"],
            6=>["FL","FR","FC","LFE","BL","BR"],
            8=>["FL","FR","FC","LFE","BL","BR","SL","SR"],
            _=>Names(count,0)
        };
    }
    static string Known(string? value)=>string.IsNullOrEmpty(value)?"unknown":value;
    public string Describe()=>string.Join("\n",new[]{format.Text,spatial.Text}.Concat(rows.Select(row=>$"{row.label.ToolTip} · {row.label.Text}")).Where(text=>text.Length>0));
    public void Update(Signal? sample){
        var count=sample?.Channels??0;
        var peaks=sample?.Peaks??[];
        var mask=sample?.Mask??0;
        if(streamPanel){
            var facts=Facts;
            format.Text=facts is {Rate:>0,Channels:>0}
                ? $"Stream: {Layout(facts.Channels,facts.Mask)} · {facts.Rate} Hz"
                : "Stream: stream format unavailable";
            mask=facts?.Channels==count?facts.Mask:0;
            if(mask==0 && count is 1 or 2 or 4 or 6 or 8)format.Text+=" (order assumed)";
            spatial.Text=facts==null
                ? Reason=="ETW disabled"?"Mode, codec, offload: need ETW (disabled)":"Mode, codec, offload: "+Reason
                : $"Mode: {Known(facts.Mode)} · {Known(facts.Share)}\nCodec: {Known(facts.Codec)} · Offload: {Known(facts.Offload)}";
        }else{
            format.Text="Device: "+Layout(count,mask)+(sample?.Rate>0?$" · {sample.Rate} Hz":"")+" · "+(sample?.Source??"format unknown");
            spatial.Text=sample?.Direction=="Playback"?"Spatial: "+sample.Spatial:"";
        }
        var length=peaks.Length>0?peaks.Length:count;
        var labels=streamPanel?SessionNames(length,length==count?mask:0):Names(length,mask);
        if(rows.Count!=length){
            rows.Clear();channels.Children.Clear();
            foreach(var name in labels){
                var line=new DockPanel{Height=18};var label=new TextBlock{Width=104,Foreground=Brushes.White};
                var meter=new ProgressBar{Minimum=0,Maximum=60,Height=6,Foreground=Brushes.MediumSeaGreen,Background=Brushes.DarkSlateGray};
                line.Children.Add(label);line.Children.Add(meter);channels.Children.Add(line);rows.Add((label,meter));
            }
        }
        for(int i=0;i<rows.Count;i++){
            double? db=i<peaks.Length&&peaks[i]>0?20*Math.Log10(peaks[i]):null;
            var position=Array.IndexOf(Speakers,labels[i]);
            rows[i].label.ToolTip=labels[i]=="M"?"Mono":position>=0?Positions[position]:"Position unspecified";
            rows[i].label.Text=labels[i]+"  "+(db.HasValue?$"{db:F1} dBFS":peaks.Length==0?"unmetered":"silent");
            rows[i].meter.Value=db.HasValue?Math.Clamp(60+db.Value,0,60):0;
        }
    }
}
