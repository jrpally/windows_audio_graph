using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AudioInspector;

internal sealed class GraphViewport : ScrollViewer {
    Point? anchor;
    Vector initialOffset;
    bool panning;

    public GraphViewport(Canvas graph){
        Content=graph;
        Background=Brushes.Black;
        CanContentScroll=false;
        VerticalScrollBarVisibility=ScrollBarVisibility.Visible;
        HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
        ToolTip="Scroll to explore the pipeline, or drag to pan. Click a card for details.";
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e){
        // Handle the wheel before nested effect lists and meters consume it.
        bool horizontal=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        int lines=SystemParameters.WheelScrollLines;
        double step=lines<0?(horizontal?ViewportWidth:ViewportHeight):lines*16d;
        double delta=e.Delta/120d*step;
        if(horizontal)ScrollToHorizontalOffset(HorizontalOffset-delta);
        else ScrollToVerticalOffset(VerticalOffset-delta);
        e.Handled=true;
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
        if(e.ChangedButton!=MouseButton.Left || IsScrollbar(e.OriginalSource as DependencyObject))return;
        // Reserve the gesture before a nested ScrollViewer can capture the press.
        // SubTree capture still delivers an ordinary release to the clicked card.
        Mouse.Capture(this,CaptureMode.SubTree);
        BeginPan(e.GetPosition(this));
        e.Handled=true;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e){
        base.OnPreviewMouseMove(e);
        if(e.LeftButton!=MouseButtonState.Pressed){EndPan();return;}
        if(PanTo(e.GetPosition(this)))e.Handled=true;
    }

    internal void BeginPan(Point position){
        anchor=position;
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
        ScrollToHorizontalOffset(initialOffset.X-movement.X);
        ScrollToVerticalOffset(initialOffset.Y-movement.Y);
        return true;
    }

    protected override void OnPreviewMouseUp(MouseButtonEventArgs e){
        base.OnPreviewMouseUp(e);
        if(e.ChangedButton!=MouseButton.Left)return;
        if(panning)e.Handled=true;
        EndPan();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e){
        base.OnLostMouseCapture(e);
        if(ReferenceEquals(e.OriginalSource,this) && !IsMouseCaptured){panning=false;anchor=null;Cursor=null;}
    }

    internal void EndPan(){
        anchor=null;
        panning=false;
        Cursor=null;
        if(IsMouseCaptured)ReleaseMouseCapture();
    }
}


