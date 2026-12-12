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

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e){
        base.OnPreviewMouseLeftButtonDown(e);
        if(IsScrollbar(e.OriginalSource as DependencyObject))return;
        anchor=e.GetPosition(this);
        initialOffset=new Vector(HorizontalOffset,VerticalOffset);
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e){
        base.OnPreviewMouseMove(e);
        if(e.LeftButton!=MouseButtonState.Pressed){EndPan();return;}
        if(anchor is not Point origin)return;
        var movement=e.GetPosition(this)-origin;
        if(!panning){
            if(Math.Abs(movement.X)<SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(movement.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            if(!CaptureMouse()){EndPan();return;}
            panning=true;
            Cursor=Cursors.ScrollAll;
        }
        ScrollToHorizontalOffset(initialOffset.X-movement.X);
        ScrollToVerticalOffset(initialOffset.Y-movement.Y);
        e.Handled=true;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e){
        base.OnPreviewMouseLeftButtonUp(e);
        if(panning)e.Handled=true;
        EndPan();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e){
        base.OnLostMouseCapture(e);
        if(!IsMouseCaptured){panning=false;anchor=null;Cursor=null;}
    }

    void EndPan(){
        anchor=null;
        if(!panning)return;
        panning=false;
        Cursor=null;
        if(IsMouseCaptured)ReleaseMouseCapture();
    }
}
