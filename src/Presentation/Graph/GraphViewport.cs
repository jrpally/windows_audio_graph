using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace AudioInspector;

internal sealed class GraphViewport : ScrollViewer {
    Point? anchor;
    Vector initialOffset;
    bool panning;
    internal BlockLayout? Blocks {get;set;}
    Action<Vector>? moveBlock;

    HwndSource? source;
    bool nativePress;
    internal bool PanOnly { get; set; }

    public GraphViewport(Canvas graph){
        Loaded+=(_,_)=>{
            source=PresentationSource.FromVisual(this) as HwndSource;
            source?.AddHook(WindowInput);
        };
        Unloaded+=(_,_)=>{
            source?.RemoveHook(WindowInput);
            source=null;
            nativePress=false;
            EndPan();
        };
        Content=graph;
        Background=Brushes.Black;
        CanContentScroll=false;
        VerticalScrollBarVisibility=ScrollBarVisibility.Visible;
        HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
        System.Windows.Automation.AutomationProperties.SetHelpText(this,"Drag blocks to move them, drag empty space to pan, or click a card for details.");
    }

    // Use message coordinates relative to the stationary viewport. Child controls
    // and inventory refreshes can replace the element under the pointer mid-drag.
    IntPtr WindowInput(IntPtr hwnd,int message,IntPtr keys,IntPtr coordinates,ref bool handled){
        const int Move=0x200, Down=0x201, Up=0x202, Wheel=0x20A, CaptureChanged=0x215;
        if(message==CaptureChanged && nativePress){
            EndPan();
            return IntPtr.Zero;
        }
        if(!IsVisible || source?.RootVisual is not Visual root ||
            message is not (Move or Down or Up or Wheel))return IntPtr.Zero;
        long parts=coordinates.ToInt64();
        var point=new Point((short)parts,(short)(parts>>16));
        if(message!=Wheel){
            point=source.CompositionTarget.TransformFromDevice.Transform(point);
            point=root.TransformToVisual(this).Transform(point);
        }else point=PointFromScreen(point);
        if(!nativePress){
            if(message is Move or Up || !new Rect(RenderSize).Contains(point)
                || IsScrollbar(InputHitTest(point) as DependencyObject))return IntPtr.Zero;
        }
        switch(message){
            case Wheel:
                ScrollWheel((short)(keys.ToInt64()>>16),(keys.ToInt64()&4)!=0);
                handled=true;
                break;
            case Down:
                BeginPan(point);
                nativePress=true;
                handled=PanOnly;
                break;
            case Move when nativePress && (keys.ToInt64()&1)!=0:
                if(PanTo(point)){
                    if(!IsMouseCaptured)Mouse.Capture(this,CaptureMode.Element);
                    handled=true;
                }
                break;
            case Up:
                handled=panning || PanOnly;
                nativePress=false;
                EndPan();
                break;
        }
        return IntPtr.Zero;
    }
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e){
        // Handle the wheel before nested effect lists and meters consume it.
        ScrollWheel(e.Delta,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled=true;
    }

    void ScrollWheel(int ticks,bool horizontal){
        int lines=SystemParameters.WheelScrollLines;
        double step=lines<0?(horizontal?ViewportWidth:ViewportHeight):lines*16d;
        double delta=ticks/120d*step;
        if(horizontal)ScrollToHorizontalOffset(HorizontalOffset-delta);
        else ScrollToVerticalOffset(VerticalOffset-delta);
    }

    static bool IsScrollbar(DependencyObject? element){
        while(element is Visual){
            if(element is ScrollBar)return true;
            element=VisualTreeHelper.GetParent(element);
        }
        return false;
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e){
        base.OnPreviewMouseDown(e);
        if(nativePress){e.Handled=true;return;}
        if(e.ChangedButton!=MouseButton.Left || IsScrollbar(e.OriginalSource as DependencyObject))return;
        // Reserve the gesture before a nested ScrollViewer can capture the press.
        // SubTree capture still delivers an ordinary release to the clicked card.
        Mouse.Capture(this,CaptureMode.SubTree);
        BeginPan(e.GetPosition(this));
        e.Handled=true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e){
        base.OnPreviewMouseMove(e);
        if(nativePress){
            if(e.LeftButton==MouseButtonState.Pressed && PanTo(e.GetPosition(this)))e.Handled=true;
            return;
        }
        if(e.LeftButton!=MouseButtonState.Pressed){EndPan();return;}
        if(PanTo(e.GetPosition(this)))e.Handled=true;
    }

    internal void BeginPan(Point position){
        panning=false;
        anchor=position;
        moveBlock=PanOnly?null:Blocks?.Grab(InputHitTest(position) as DependencyObject);
        initialOffset=new Vector(HorizontalOffset,VerticalOffset);
    }

    internal bool PanTo(Point position){
        if(anchor is not Point origin)return false;
        var movement=position-origin;
        if(!panning){
            if(Math.Abs(movement.X)<SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(movement.Y)<SystemParameters.MinimumVerticalDragDistance)return false;
            panning=true;
            Cursor=Cursors.ScrollAll;
        }
        if(moveBlock!=null){
            moveBlock(movement/((Canvas)Content).LayoutTransform.Value.M11);
            return true;
        }
        if(ScrollableWidth>0)ScrollToHorizontalOffset(initialOffset.X-movement.X);
        ScrollToVerticalOffset(initialOffset.Y-movement.Y);
        return true;
    }

    protected override void OnMouseLeave(MouseEventArgs e){
        base.OnMouseLeave(e);
        if(!IsMouseCaptured)EndPan();
    }

    protected override void OnPreviewMouseUp(MouseButtonEventArgs e){
        base.OnPreviewMouseUp(e);
        if(e.ChangedButton!=MouseButton.Left)return;
        if(panning || PanOnly)e.Handled=true;
        EndPan();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e){
        base.OnLostMouseCapture(e);
        if(ReferenceEquals(e.OriginalSource,this) && !IsMouseCaptured)EndPan();
    }

    internal void EndPan(){
        nativePress=false;
        moveBlock=null;
        anchor=null;
        panning=false;
        Cursor=null;
        if(IsMouseCaptured)ReleaseMouseCapture();
    }
}
