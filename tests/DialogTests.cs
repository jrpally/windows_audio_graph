using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AudioInspector;
internal static class DialogTests {
    [DllImport("user32")] static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] static extern nint SendMessage(nint hwnd,int message,nint w,nint l);
    [DllImport("user32.dll")] static extern int GetWindowLong(nint hwnd,int index);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(nint hwnd);
    internal static void Stress(){
        var owner=new Window{ShowInTaskbar=false,ShowActivated=false,Width=480,Height=320};
        var canvas=new System.Windows.Controls.Canvas{Width=12000,Height=5000};
        var scroll=new System.Windows.Controls.ScrollViewer{Content=canvas};
        owner.Content=scroll;
        owner.Show();
        var parent=new WindowInteropHelper(owner).Handle;
        try{
            var content=new System.Windows.Controls.TextBlock{Text="Reused details"};
            for(int i=0;i<30;i++){
                var kind=(DetailKind)(i%3);
                InspectorDialog.Present(owner,kind,"Stress",content,500,360);
                var child=owner.OwnedWindows.Cast<Window>().Single();
                var hwnd=new WindowInteropHelper(child).Handle;
                if((GetWindowLong(hwnd,-16)&0x20000)!=0)throw new Exception("Dialog has a minimize button");
                SendMessage(hwnd,0x10,0,0);
                if(IsWindow(hwnd)||content.Parent!=null||owner.OwnedWindows.Count!=0||!IsWindowEnabled(parent))
                    throw new Exception("Native close did not release dialog "+i);
            }
            for(int i=0;i<5;i++){
                var modal=new InspectorDialog(owner){Width=240,Height=120};
                nint hwnd=0;
                modal.Loaded+=(_,_)=>{
                    hwnd=new WindowInteropHelper(modal).Handle;
                    modal.Dispatcher.InvokeAsync(()=>SendMessage(hwnd,0x10,0,0));
                };
                modal.ShowDialog();
                if(hwnd==0||IsWindow(hwnd)||!IsWindowEnabled(parent))throw new Exception("Modal blocked its owner");
            }
            using var stop=new CancellationTokenSource();
            using var bytes=new System.IO.MemoryStream();
            owner.Closing+=(_,_)=>stop.Cancel();
            owner.UpdateLayout();
            var completed=GraphImage.WritePngAsync(canvas,scroll,false,bytes,stop.Token);
            var ready=new System.Windows.Threading.DispatcherFrame();
            var deadline=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(10)};
            deadline.Tick+=(_,_)=>ready.Continue=false;
            deadline.Start();
            try{
                _=completed.ContinueWith(_=>owner.Dispatcher.InvokeAsync(()=>ready.Continue=false),TaskScheduler.Default);
                System.Windows.Threading.Dispatcher.PushFrame(ready);
                if(!completed.IsCompletedSuccessfully||bytes.Length==0)throw new Exception("Background PNG failed "+completed.Exception);
            }finally{deadline.Stop();}
            bytes.SetLength(0);
            var job=GraphImage.WritePngAsync(canvas,scroll,true,bytes,stop.Token);
            var frame=new System.Windows.Threading.DispatcherFrame();
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
            timer.Tick+=(_,_)=>frame.Continue=false;
            timer.Start();
            try{
                owner.Dispatcher.InvokeAsync(()=>SendMessage(parent,0x10,0,0),System.Windows.Threading.DispatcherPriority.Input);
                _=job.ContinueWith(_=>owner.Dispatcher.InvokeAsync(()=>frame.Continue=false),TaskScheduler.Default);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                if(IsWindow(parent)||!job.IsCanceled)throw new Exception("Close during export failed: "+job.Status+" "+job.Exception);
            }finally{timer.Stop();}
        }finally{if(owner.IsVisible)owner.Close();}
    }
    internal static void Run(){
        Stress();
        var owner=new Window{ShowInTaskbar=false,ShowActivated=false,Width=200,Height=100};
        owner.Show();
        try{
            var sample=new VendorSample();
            sample.Handles.Add(new(42,"audiodg.exe","Section","Shared"));
            sample.Handles.Add(new(77,"svchost.exe","Section","Shared"));
            sample.Handles.Add(new(77,"svchost.exe","Event","Unrelated"));
            for(int i=0;i<8;i++){
                new HostHandles(sample).Open(owner);
                new HostHandles(sample).Open(owner);
                if(owner.OwnedWindows.Count!=1)throw new Exception($"Repeated handle clicks created {owner.OwnedWindows.Count} overlapping windows");
                var child=owner.OwnedWindows[0];
                var panel=(System.Windows.Controls.DockPanel)child.Content;
                var table=panel.Children.OfType<System.Windows.Controls.DataGrid>().Single();
                var boxes=panel.Children.OfType<System.Windows.Controls.TextBox>();
                var details=boxes.Single(b=>b.IsReadOnly).Text;
                if(table.Items.Count!=1||table.Columns.Count!=3||!details.Contains("PID 42")||details.Contains("svchost")||details.Contains("77"))
                    throw new Exception("Non-host details leaked into audio host view");
                boxes.Single(b=>!b.IsReadOnly).Text="svchost";
                if(table.Items.Count!=0)throw new Exception("Search matched a non-host holder");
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
