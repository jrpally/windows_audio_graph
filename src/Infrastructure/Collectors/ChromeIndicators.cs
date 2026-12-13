using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Text;

namespace AudioInspector;

public record ChromeWindow(long Handle,int BrowserPid,int[] PlayingPositions,string Status);

internal static class ChromeIndicators {
    delegate bool Visit(nint hwnd,nint data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit visit,nint data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(nint hwnd,StringBuilder name,int size);
    static int busy;
    internal static bool Playing(string label)=>label.Split(" - ").Skip(1).Any(part=>
        part is "Audio playing" or "Reproduciendo audio" or "Audio en reproducción");

    // Walk browser controls only. Never descend into a page or retain its title.
    static IEnumerable<AutomationElement> Tabs(AutomationElement root,int depth=0){
        if(depth>12)yield break;
        foreach(AutomationElement element in root.FindAll(TreeScope.Children,Condition.TrueCondition)){
            var type=element.Current.ControlType;
            if(type==ControlType.TabItem){yield return element;continue;}
            if(type==ControlType.Pane||type==ControlType.Group||type==ControlType.Tab||type==ControlType.Custom)
                foreach(var tab in Tabs(element,depth+1))yield return tab;
        }
    }

    internal static ChromeWindow[] Read(Snapshot s){
        var ids=s.Vendor.Tree.Where(p=>string.Equals(p.Name,"chrome.exe",StringComparison.OrdinalIgnoreCase)).Select(p=>p.Pid).ToHashSet();
        if(ids.Count==0)return [];
        var windows=new List<ChromeWindow>();
        EnumWindows((h,_)=>{
            GetWindowThreadProcessId(h,out int pid);
            var name=new StringBuilder(128);
            if(ids.Contains(pid)&&IsWindowVisible(h)&&GetClassName(h,name,128)>0&&name.ToString()=="Chrome_WidgetWin_1")
                windows.Add(new(h,pid,[],"indicator unavailable"));
            return true;
        },0);
        var fallback=windows.OrderBy(w=>w.Handle).ToArray();
        if(fallback.Length==0||Interlocked.Exchange(ref busy,1)!=0)return fallback;
        var work=Task.Run(()=>{
            try{return fallback.Select(Inspect).ToArray();}
            finally{Volatile.Write(ref busy,0);}
        });
        return work.Wait(750)?work.Result:fallback;
    }

    static ChromeWindow Inspect(ChromeWindow window){
        try{
            var root=AutomationElement.FromHandle((nint)window.Handle);
            if(root.Current.ProcessId!=window.BrowserPid)return window;
            int index=0;
            var positions=new List<int>();
            foreach(var tab in Tabs(root)){
                index++;
                if(Playing(tab.Current.Name))positions.Add(index);
            }
            return window with {PlayingPositions=positions.ToArray(),Status=index==0?"indicator unavailable":
                positions.Count==0?"no recognized audio indicator":"audio indicator observed"};
        }catch(Exception){return window;}
    }
}
