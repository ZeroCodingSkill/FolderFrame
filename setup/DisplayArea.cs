using System;
using System.Runtime.InteropServices;

// Screen geometry only affects Settings. Shell requests already use pixels.
internal sealed class DisplayArea {
    [StructLayout(LayoutKind.Sequential)]
    internal struct Box {
        internal int Left,Top,Right,Bottom;
        internal int Width=>Right-Left;
        internal int Height=>Bottom-Top;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo {internal int Size; internal Box Bounds,Work; internal uint Flags;}
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint flags);
    [DllImport("user32.dll",ExactSpelling=true)] static extern bool GetMonitorInfoW(IntPtr monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Box rect);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out Box rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    internal readonly Box Bounds,Work;
    internal readonly uint Dpi;
    internal readonly int Count;
    internal readonly int WindowAwareness;
    internal readonly double FrameHeight;
    internal double Units(int pixels)=>pixels*96.0/Dpi;
    internal double AvailableWidth=>Math.Max(1,Math.Floor(Units(Work.Width))-16);
    internal double AvailableHeight=>Math.Max(1,Math.Floor(Units(Work.Height))-16);
    DisplayArea(MonitorInfo info,uint dpi,int frame,int awareness){
        Bounds=info.Bounds;Work=info.Work;Dpi=dpi;Count=GetSystemMetrics(80);
        WindowAwareness=awareness;
        FrameHeight=frame>0?Math.Ceiling(Units(frame)):44;
    }
    internal static DisplayArea Read(IntPtr window){
        IntPtr previous=IntPtr.Zero;
        try {
            var hwnd=window==IntPtr.Zero?GetShellWindow():window;
            if(hwnd==IntPtr.Zero)return null;
            // Keep the worker's coordinates consistent with the window.
            var context=GetWindowDpiAwarenessContext(hwnd);
            if(context!=IntPtr.Zero)previous=SetThreadDpiAwarenessContext(context);
            var monitor=MonitorFromWindow(hwnd,2);
            var info=new MonitorInfo{ Size=Marshal.SizeOf(typeof(MonitorInfo)) };
            uint dpi=GetDpiForWindow(hwnd);
            if(monitor==IntPtr.Zero||dpi==0||!GetMonitorInfoW(monitor,ref info)||
               info.Work.Width<=0||info.Work.Height<=0)return null;
            Box rect,client;
            int frame=GetWindowRect(hwnd,out rect)&&GetClientRect(hwnd,out client)?rect.Height-client.Height:0;
            // A desktop fallback describes its monitor only. Do not infer
            // how Windows scales the settings app from another window.
            int awareness=window==IntPtr.Zero||context==IntPtr.Zero?-1:GetAwarenessFromDpiAwarenessContext(context);
            return new DisplayArea(info,dpi,frame,awareness);
        } catch(EntryPointNotFoundException){return null;}
        finally {if(previous!=IntPtr.Zero)SetThreadDpiAwarenessContext(previous);}
    }
    // Only called for our own loaded settings window after WPF layout.
    internal void KeepInWorkArea(IntPtr window){
        Box rect;
        if(window==IntPtr.Zero||!GetWindowRect(window,out rect)||rect.Width<1||rect.Height<1)return;
        int x=Math.Max(Work.Left,Math.Min(rect.Left,Work.Right-rect.Width));
        int y=Math.Max(Work.Top,Math.Min(rect.Top,Work.Bottom-rect.Height));
        if(x!=rect.Left||y!=rect.Top)SetWindowPos(window,IntPtr.Zero,x,y,0,0,0x0001|0x0004|0x0010|0x0200);
    }
}
