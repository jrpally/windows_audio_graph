using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace AudioInspector;
internal sealed class TrafficView : DockPanel, IDisposable {
    readonly HostTraffic monitor=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly TextBlock status=new(){Foreground=Brushes.LightSteelBlue,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(10)};
    readonly DataGrid table=new(){Background=Brushes.Black,Foreground=Brushes.White,IsReadOnly=true,
        RowBackground=new SolidColorBrush(Color.FromRgb(8,17,27)),AlternatingRowBackground=new SolidColorBrush(Color.FromRgb(18,30,44)),
        HeadersVisibility=DataGridHeadersVisibility.Column,GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,
        HorizontalGridLinesBrush=Brushes.DarkSlateGray,RowHeight=32,ColumnWidth=DataGridLength.SizeToCells,
        ColumnHeaderStyle=new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)){
            Setters={new Setter(Control.ForegroundProperty,Brushes.Black),new Setter(Control.PaddingProperty,new Thickness(8))}}};
    internal TrafficView(){
        Background=Brushes.Black;
        SetDock(status,Dock.Top);Children.Add(status);Children.Add(table);
        table.AutoGeneratingColumn+=(_,e)=>{
            e.Column.Header=e.PropertyName switch{"HostPid"=>"audiodg PID","PeerPid"=>"Remote PID","Peer"=>"Remote process","LastUtc"=>"Last seen (UTC)",_=>e.PropertyName};
            e.Column.Width=DataGridLength.Auto;
            if(e.PropertyName=="LastUtc"&&e.Column is DataGridTextColumn col)col.Binding.StringFormat="HH:mm:ss.fff";
        };
        timer.Tick+=(_,_)=>Refresh();
    }
    internal void Update(VendorSample v)=>monitor.Update(v);
    internal TrafficReport? Report()=>monitor.Report();
    internal void Start(VendorSample? v){monitor.Start(v);Refresh();timer.Start();}
    internal void Pause(bool paused){monitor.Pause(paused);Refresh();}
    void Refresh(){
        if(Report() is not {} report)return;
        status.Text=$"audiodg.exe · {report.Status}\nCorrelated ALPC messages and RPC calls. Counts are separate and may overlap. No payloads. Endpoint and effect attribution unknown.\nUnresolved host events: {report.Unresolved}   ·   Local buffer drops: {report.Dropped}"+
            (report.Rows.Length==0?"   ·   No correlated peers observed yet.":"");
        table.ItemsSource=report.Rows;
    }
    public void Dispose(){timer.Stop();monitor.Dispose();table.ItemsSource=null;status.Text="";}
}
