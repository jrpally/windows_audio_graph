using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AudioInspector;
internal static class DialogTests {
    [DllImport("user32")] static extern bool IsWindow(nint hwnd);
    internal static void Run(){
        var owner=new Window{ShowInTaskbar=false,ShowActivated=false,Width=200,Height=100};
        owner.Show();
        try{
            for(int i=0;i<8;i++){
                new HostHandles(new()).Open(owner);
                new HostHandles(new()).Open(owner);
                if(owner.OwnedWindows.Count!=1)throw new Exception($"Repeated handle clicks created {owner.OwnedWindows.Count} overlapping windows");
                var child=owner.OwnedWindows[0];
                var hwnd=new WindowInteropHelper(child).Handle;
                if(child.ShowInTaskbar||!IsWindow(hwnd))throw new Exception("Invalid dialog ownership");
                child.Close();
                if(owner.OwnedWindows.Count!=0||IsWindow(hwnd))throw new Exception("Handle window survived dismissal");
            }
            var component=new System.Windows.Controls.TextBlock();
            for(int i=0;i<3;i++){
                InspectorDialog.Present(owner,DetailKind.Component,"Component",component,600,400);
                InspectorDialog.Present(owner,DetailKind.Event,"Event",new System.Windows.Controls.TextBlock(),600,400);
            }
            if(owner.OwnedWindows.Count!=2)throw new Exception("Detail windows were duplicated or merged");
            var modal=new InspectorDialog(owner);
            nint modalHandle=0;
            modal.Loaded+=(_,_)=>{
                modalHandle=new WindowInteropHelper(modal).Handle;
                modal.Dispatcher.InvokeAsync(()=>modal.Close());
            };
            modal.ShowDialog();
            if(modalHandle==0||IsWindow(modalHandle)||!owner.IsEnabled)throw new Exception("Modal dialog did not release its owner");
            var handles=owner.OwnedWindows.Cast<Window>().Select(w=>new WindowInteropHelper(w).Handle).ToArray();
            owner.Close();
            if(handles.Any(IsWindow)||component.Parent!=null)throw new Exception("Owner shutdown left a dialog or content attached");
        }finally{if(owner.IsVisible)owner.Close();}
    }
}
