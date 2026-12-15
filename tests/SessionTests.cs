using System.Windows.Controls;

namespace AudioInspector;
internal static class SessionTests {
    internal static void Run(){
        var path=System.IO.Path.GetTempFileName();
        try{
            var sample=new BrowserSample("GraphAudioTabs/1",DateTime.UtcNow,[new(101,1,false),new(102,1,false)]);
            System.IO.File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(sample));
            var evidence=new Snapshot{ChromeTabs=BrowserSample.Read(path,DateTime.UtcNow)};
            var panel=new PlayerStrip();
            panel.Show(evidence);
            var cards=(WrapPanel)((ScrollViewer)panel.Children[1]).Content;
            if(cards.Children.Count!=3||evidence.Nodes.Count!=0)throw new Exception("Two tab reports must remain separate from process nodes");
            try{BrowserSample.Read(path,sample.Utc.AddSeconds(12));throw new Exception("Stale tabs accepted");}
            catch(System.IO.InvalidDataException){}
        }finally{System.IO.File.Delete(path);}
        foreach(bool samePid in new[]{true,false}){
            var s=new Snapshot();
            s.Directions["speaker"]="Render";
            s.Add(new("speaker","Endpoint","Speakers","Active","Test",""));
            foreach(int pid in new[]{22132,22133})
                s.Vendor.Tree.Add(new(pid,1,1,"chrome.exe",null,null,null,false));
            RouteSample Session(string instance,string pid)=>new("speaker","Speakers",instance,pid,"Active","Session","OK",new("Playback",0.5,2,3,48000,"Test","None",[0.5,0.2]));
            var first=Session("first","22132");
            var second=Session("second",samePid?"22132":"22133");
            var preview=SessionEvidence.Preview(new([first,second,first],[],true));
            if(preview.Directions["speaker"]!="Render" || preview.Nodes.Values.Count(n=>n.Kind=="Session")!=2 ||
                preview.FinishedUtc!=default)throw new Exception("Invalid startup graph");
            SessionEvidence.Supplement(s,new([first,first],[],true));
            if(s.Nodes.Values.Count(n=>n.Kind=="Session")!=1)throw new Exception("Invented a session for a second browser process");
            var idle=first with{State="Inactive"};
            if(!SessionEvidence.Reconcile(s,new([idle],[],false))||s.Nodes["session:first"].State!="Inactive"||
                SessionEvidence.Reconcile(s,new([idle],[],false))||!SessionEvidence.Reconcile(s,new([first],[],false)))
                throw new Exception("Live session state transition missed");
            var endpoint=first with{SessionId=""};
            if(SessionEvidence.Reconcile(s,new([endpoint],["partial"],true))||
                !SessionEvidence.Reconcile(s,new([endpoint],[],true))||s.Nodes["session:first"].State!="Expired")
                throw new Exception("Unexpected missing session behavior");
            SessionEvidence.Reconcile(s,new([first],[],true));
            if(!ChromeIndicators.Playing("Test - YouTube - Audio playing")||
                ChromeIndicators.Playing("Test - Audio muted")||ChromeIndicators.Playing("Audio playing tutorial"))
                throw new Exception("Incorrect Chrome speaker detection");
            var view=new Canvas();
            var diagram=new PipelineDiagram(view);
            s.ChromeWindows=[new(123,900,[1],"observed"),new(456,900,[1],"observed")];
            Border[] BrowserCards()=>view.Children.OfType<Border>().Where(b=>b.Tag is string k&&k.StartsWith("browser:")).ToArray();
            diagram.Live(s,false,_=>{});
            var sources=BrowserCards();
            if(sources.Length!=2||Canvas.GetLeft(sources[0])==Canvas.GetLeft(sources[1])||
                view.Children.OfType<Border>().Count(b=>b.Tag is string k&&k.StartsWith("process:session:"))!=1)
                throw new Exception("Expected two windows over one Windows session");
            s.Vendor.Tree.Add(new(15420,1,1,"Microsoft.Media.Player.exe",null,null,null,false));
            var player=Session("player","15420");
            SessionEvidence.Supplement(s,new([first,player],[],true));
            s.ChromeWindows=[new(123,900,[],"unknown"),new(456,900,[4,5],"observed"){WindowTitle="Private window",TabTitles=new(){[4]=ChromeIndicators.Title("First video - YouTube - Audio playing"),[5]="Second video"}}];
            diagram.Live(s,false,_=>{});
            var media=new MediaItem("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic","Playing",@"C:\Private\Surround Test.wav");
            s.MediaItems.Add(media);
            diagram.Live(s,false,_=>{});
            var mediaCard=view.Children.OfType<Border>().Single(b=>b.Tag as string=="media:session:player");
            if(media.Caption()!=("Reported filename","Surround Test.wav")||
                (media with{Title="Surround Test"}).Caption().Kind!="Media title"||
                !mediaCard.ToolTip.ToString()!.Contains("Surround Test.wav")||
                mediaCard.ToolTip.ToString()!.Contains("Private")||
                System.Text.Json.JsonSerializer.Serialize(diagram.Export()).Contains("Surround Test.wav"))
                throw new Exception("Media file display or privacy failure");
            s.MediaItems.Clear();
            var labels=BrowserCards().Select(b=>((TextBlock)((StackPanel)b.Child).Children[0]).Text).ToArray();
            if(!labels.SequenceEqual(new[]{"First video - YouTube","Second video"})||
                System.Text.Json.JsonSerializer.Serialize(s.ChromeWindows).Contains("Private window")||
                System.Text.Json.JsonSerializer.Serialize(diagram.Export()).Contains("First video"))
                throw new Exception("Chrome captions missing or exported");
            var lane=view.Children.OfType<Border>().Single(b=>b.Tag is string k&&k.StartsWith("process:session:")&&k.EndsWith("first"));
            if(BrowserCards().Length!=2||BrowserCards().Any(b=>Canvas.GetLeft(b)<Canvas.GetLeft(lane)||
                Canvas.GetLeft(b)+b.Width>Canvas.GetLeft(lane)+lane.Width||Canvas.GetTop(b)+b.Height>Canvas.GetTop(lane)))
                throw new Exception("Chrome tabs must fit above their audio lane");
            s.ChromeTabs=new("GraphAudioTabs/1",DateTime.UtcNow,[new(20,1,true)]);
            diagram.Live(s,false,_=>{});
            if(BrowserCards().Single().Tag as string!="browser:tab:20")throw new Exception("Double counted helper and UIA");
            s.ChromeTabs=null;
            s.ChromeWindows=[new(123,900,[],"no recognized audio indicator"){WindowTitle="Search results"},
                new(456,900,[],"indicator unavailable"){WindowTitle="Ordinary window"}];
            diagram.Live(s,false,_=>{});
            if(BrowserCards().Length!=0||view.Children.OfType<TextBlock>().Any(t=>t.Text.Contains("audio indicators")))
                throw new Exception("Idle Chrome windows appeared as media sources");
            s.ChromeWindows=[];
            diagram.Live(s,false,_=>{});
            if(BrowserCards().Length!=0)throw new Exception("Stale Chrome windows");
            s.Edges.RemoveAll(e=>e.From=="pid:15420"||e.From.EndsWith("player"));
            s.Nodes.Remove("pid:15420");
            SessionEvidence.Supplement(s,new([first,second],[],true));
            var canvas=new Canvas();
            var graph=new PipelineDiagram(canvas);
            graph.Live(s,false,_=>{});
            var cards=canvas.Children.OfType<Border>().Where(b=>b.Tag is string k&&k.StartsWith("process:session:")).ToArray();
            if(cards.Length!=2||Canvas.GetLeft(cards[0])==Canvas.GetLeft(cards[1])||
                s.Nodes.Values.Count(n=>n.Kind=="Process")!=(samePid?1:2))throw new Exception("Browser session lanes merged");
            if(!SessionEvidence.Describe(s,"pid:22132").StartsWith(samePid?"2 active":"1 active"))throw new Exception("Incorrect session count");
        }
    }
}
