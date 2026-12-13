using System.Windows;
using System.Windows.Input;

namespace AudioInspector;

internal enum DetailKind { Component, Event, Handles }

internal class InspectorDialog : Window {
    readonly DetailKind? kind;
    internal InspectorDialog(Window owner,DetailKind? role=null){
        kind=role;
        Owner=owner;
        ShowInTaskbar=false;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        KeyDown+=(_,e)=>{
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
