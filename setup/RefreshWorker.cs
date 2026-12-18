using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

// A short-lived worker keeps the shell's COM cache and file handles out
// of the main process. The optional sign-in companion has its own lifecycle.
internal static class RefreshWorker {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr LoadLibraryEx(string path,IntPtr file,int flags);
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Ansi)]
    static extern IntPtr GetProcAddress(IntPtr module,string symbol);
    [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate int Refresh(int enabled);

    internal static bool HasEntryPoint(Registration fixture){
        if(!fixture.CanRefresh(true))return false;
        var module=LoadLibraryEx(fixture.Dll,IntPtr.Zero,0x100|0x800);
        if(module==IntPtr.Zero)return false;
        try{return GetProcAddress(module,"RefreshOpenFolderViews")!=IntPtr.Zero;}
        finally{FreeLibrary(module);}
    }

    internal static int Run(bool enabled){
        var setup=Registration.Current();
        // Only use the known local installation and its verified provider.
        if(!setup.CanRefresh(enabled))return 2;
        using(var pinned=File.Open(setup.Dll,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(!setup.CanRefresh(enabled))return 2;
            var module=LoadLibraryEx(setup.Dll,IntPtr.Zero,0x100|0x800);
            if(module==IntPtr.Zero)return 3;
            try{
                var fn=GetProcAddress(module,"RefreshOpenFolderViews");
                if(fn==IntPtr.Zero)return 4;
                var refresh=(Refresh)Marshal.GetDelegateForFunctionPointer(fn,typeof(Refresh));
                return refresh(enabled?1:0)<0?5:0;
            }finally{FreeLibrary(module);}
        }
    }
    internal static bool TryRefresh(bool enabled){
        try{
            var info=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
                enabled?"--refresh-active":"--refresh-removed"){
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                WorkingDirectory=Environment.SystemDirectory
            };
            using(var worker=Process.Start(info)){
                return worker!=null&&worker.WaitForExit(5500)&&worker.ExitCode==0;
            }
        }catch(Exception){return false;}
    }
}
