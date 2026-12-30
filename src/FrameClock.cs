using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

namespace NuonotaPet;

// Layered WPF windows can get uneven bursts of Rendering callbacks on mixed
// 60/120 Hz desktops. Request one UI update per deadline, never a backlog.
// The individual timer does not change Windows' global timer resolution.
internal sealed class FrameClock : IDisposable
{
    const uint TimerHighResolution=2, TimerAccess=0x00100002; // SYNCHRONIZE | TIMER_MODIFY_STATE
    [DllImport("kernel32.dll",EntryPoint="CreateWaitableTimerExW")]
    static extern SafeWaitHandle CreateTimer(IntPtr attributes,IntPtr name,uint flags,uint access);
    [DllImport("kernel32.dll")]
    static extern bool SetWaitableTimer(SafeWaitHandle timer,ref long due,int period,IntPtr fn,IntPtr arg,bool resume);
    sealed class Deadline : WaitHandle
    {
        public Deadline(SafeWaitHandle handle)=>SafeWaitHandle=handle;
    }
    readonly Deadline timer;
    readonly AutoResetEvent signal=new(false);
    readonly Dispatcher ui;
    readonly Action render;
    readonly Thread thread;
    int rate,posted;
    volatile bool stopped;
    public int Rate
    {
        set { if(Interlocked.Exchange(ref rate,value)!=value)signal.Set(); }
    }
    public static FrameClock? Start(Dispatcher dispatcher,Action draw,int hz)
    {
        var handle=CreateTimer(IntPtr.Zero,IntPtr.Zero,TimerHighResolution,TimerAccess);
        if(handle.IsInvalid){handle.Dispose();return null;}
        return new FrameClock(dispatcher,draw,hz,handle);
    }
    FrameClock(Dispatcher dispatcher,Action draw,int hz,SafeWaitHandle handle)
    {
        timer=new Deadline(handle);ui=dispatcher;render=draw;rate=hz;
        thread=new Thread(Run){Name="Nuonota frame clock",IsBackground=true};
        thread.Start();
    }
    void Run()
    {
        WaitHandle[] handles={signal,timer};
        double next=Stopwatch.GetTimestamp();
        Action present=()=>
        {
            try {if(!stopped)render();}
            finally {Volatile.Write(ref posted,0);}
        };
        while(!stopped)
        {
            double step=Stopwatch.Frequency/(double)Volatile.Read(ref rate);
            double now=Stopwatch.GetTimestamp();
            next=Math.Max(next+step,now+step*.35);
            long due=-Math.Max(1L,(long)((next-now)*(TimeSpan.TicksPerSecond/(double)Stopwatch.Frequency)));
            // An unexpected timer failure still leaves a usable animation.
            bool reset=SetWaitableTimer(timer.SafeWaitHandle,ref due,0,IntPtr.Zero,IntPtr.Zero,false)
                ?WaitHandle.WaitAny(handles)==0:signal.WaitOne(Math.Max(1,(int)(-due/TimeSpan.TicksPerMillisecond)));
            if(reset){next=Stopwatch.GetTimestamp();continue;}
            if(!stopped&&Interlocked.Exchange(ref posted,1)==0)
                ui.InvokeAsync(present,DispatcherPriority.Render);
        }
    }
    public void Dispose()
    {
        if(stopped)return;
        stopped=true;signal.Set();thread.Join();
        timer.Dispose();signal.Dispose();
    }
}
