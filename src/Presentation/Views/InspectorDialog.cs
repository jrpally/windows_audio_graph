using System.Windows;
using System.Windows.Input;

namespace AudioInspector;

internal enum DetailKind { Component, Event, Handles }

internal class InspectorDialog : Window {
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(nint hwnd,int index);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int SetWindowLong(nint hwnd,int index,int value);
    readonly DetailKind? kind;
    internal InspectorDialog(Window owner,DetailKind? role=null){
        kind=role;
        Owner=owner;
        ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        // Owned tool windows have no independent taskbar entry. Keep resize grips,
        // but remove minimize so a modal owner cannot become inaccessible.
        WindowStyle=WindowStyle.ToolWindow;
        SourceInitialized+=(_,_)=>{
            var handle=new System.Windows.Interop.WindowInteropHelper(this).Handle;
            SetWindowLong(handle,-16,GetWindowLong(handle,-16)&~0x20000);
        };
        PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Escape)return;
            e.Handled=true;
            Close();
        };
        Closed+=(_,_)=>Content=null;
    }

    internal static void Present(Window owner,DetailKind role,string title,FrameworkElement content,double width,double height){
        if(!owner.IsVisible || owner.Dispatcher.HasShutdownStarted)return;
        var existing=owner.OwnedWindows.OfType<InspectorDialog>().FirstOrDefault(w=>w.kind==role);
        if(existing!=null){
            existing.Content=content;
            if(existing.WindowState==WindowState.Minimized)existing.WindowState=WindowState.Normal;
            existing.Activate();
            return;
        }
        new InspectorDialog(owner,role){
            Title=title,Content=content,Width=width,Height=height,MinWidth=480,MinHeight=340,
            Background=System.Windows.Media.Brushes.Black
        }.Show();
    }
}
