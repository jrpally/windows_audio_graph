using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AudioInspector;

internal sealed class StartupTests : IRouteSource {
    readonly int uiThread=Environment.CurrentManagedThreadId;
    bool worker;
    public async IAsyncEnumerable<RouteFrame> Read([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellation){
        worker=Environment.CurrentManagedThreadId!=uiThread;
        yield return new([new("output","Startup speakers","","","Active","","OK",
            new("Playback",0.5,2,3,48000,"Test","None",[0.5,0.2]))],[],true);
        await Task.Delay(Timeout.Infinite,cancellation);
    }

    internal static void Run(){
        var source=new StartupTests();
        var pending=new TaskCompletionSource<Snapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started=new TaskCompletionSource();
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var window=new Inspector(source){
            ShowActivated=false,ShowInTaskbar=false,Opacity=0,
            Collect=token=>{started.TrySetResult();return pending.Task.WaitAsync(token);}
        };
        var loop=new DispatcherFrame();
        var footer=((DockPanel)window.Content).Children.OfType<TextBlock>().Single();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(20)};
        timer.Tick+=(_,_)=>{
            if(watch.ElapsedMilliseconds>5000 || (started.Task.IsCompleted && footer.Text.StartsWith("Live preview")))
                loop.Continue=false;
        };
        try{
            window.Show();
            timer.Start();
            Dispatcher.PushFrame(loop);
            if(!source.worker || !started.Task.IsCompleted || !footer.Text.StartsWith("Live preview"))
                throw new Exception("Startup blocked behind inventory or ran collector on UI thread. "+footer.Text);
            Console.WriteLine($"Synthetic live preview while inventory blocked: {watch.ElapsedMilliseconds} ms");
        }finally{
            timer.Stop();
            window.Close();
            pending.TrySetCanceled();
        }
    }
}
