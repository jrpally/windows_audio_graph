using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace AudioInspector;
internal sealed class PlayerStrip:DockPanel {
    readonly WrapPanel cards=new();
    readonly Button connect=new(){Content="Chrome tabs…",Padding=new Thickness(9,4,9,4),Margin=new Thickness(4)};
    string? path;
    Snapshot? last;
    internal PlayerStrip(){
        Background=Brushes.Black;
        connect.ToolTip="Load the chrome-helper folder beside AudioInspector.exe in chrome://extensions (Developer mode → Load unpacked). Open its toolbar icon and choose a new JSON file. Select that file here.";
        Children.Add(connect);
        Children.Add(new ScrollViewer{MaxHeight=108,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=cards});
        connect.Click+=(_,_)=>{
            if(path!=null){path=null;connect.Content="Chrome tabs…";}
            else{
                var dialog=new OpenFileDialog{Title="Select the live JSON file from Graph Audio · Audible Tabs",Filter="Chrome tab sample|*.json"};
                if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
                path=dialog.FileName;
                connect.Content="Disconnect tabs";
            }
            if(last!=null)Update(last);
        };
    }
    internal void Update(Snapshot s){
        last=s;
        s.ChromeTabs=null;
        string? error=null;
        if(path!=null)try{s.ChromeTabs=BrowserSample.Read(path,DateTime.UtcNow);}
        catch(Exception e){error=e.Message;}
        Show(s,error);
    }
    internal void Show(Snapshot s,string? error=null){
        cards.Children.Clear();
        void Label(string text,Brush color,string hint){
            cards.Children.Add(new Border{BorderBrush=color,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(5),
                Margin=new Thickness(3),Padding=new Thickness(8,4,8,4),ToolTip=hint,Child=new TextBlock{Text=text,Foreground=color,TextWrapping=TextWrapping.Wrap}});
        }
        const string hint="Player evidence is separate from Windows audio sessions. Tab IDs are not process IDs. Endpoint association unknown.";
        Label("Players · separate from Windows sessions",Brushes.Silver,hint);
        if(error!=null)Label("Tab data unavailable · "+error,Brushes.Orange,hint);
        if(s.ChromeTabs is {} sample){
            if(sample.Tabs.Length==0)Label("Chrome · no recent audible tabs",Brushes.Silver,hint);
            foreach(var t in sample.Tabs)
                Label($"Chrome · window {t.WindowId} · tab {t.TabId} · "+(t.Muted switch{true=>"muted",false=>"recent audio",_=>"mute unknown"}),
                    t.Muted==false?Brushes.MediumSeaGreen:Brushes.LightSteelBlue,hint);
        }
        if(s.PlayingMediaApps.Count==0&&s.ChromeTabs==null&&!s.ChromeWindows.Any(w=>w.PlayingPositions.Length>0))Label("No reported players",Brushes.LightSteelBlue,s.PlayerStatus);
        for(int i=0;i<s.PlayingMediaApps.Count;i++)
            Label($"Media controls {i+1} · {s.PlayingMediaApps[i]}",Brushes.LightSteelBlue,hint+" This can overlap a browser tab.");
    }
}
