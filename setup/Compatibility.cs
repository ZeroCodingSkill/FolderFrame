using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

// This lives in Settings and runs only on request. No paths, account names,
// window titles, file contents or raw exception text are included in a report.
internal static class Compatibility {
    const ushort X64=0x8664,Arm64=0xaa64;
    const uint SsfIconsOnly=0x01000000;
    const uint IconsOnlyBit=1u<<14;
    const string Policy=@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
    const string Advanced=@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    const string Approvals=@"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved";
    internal const string ArchitectureWarning="The File Explorer extension in this version of FolderFrame only works on Windows 11 for x64 PCs.";
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool IsWow64Process2(IntPtr process,out ushort application,out ushort native);
    [DllImport("shell32.dll")] static extern void SHGetSettings(ref uint state,uint mask);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    static ushort Machine(){
        try {
            ushort app,os;
            return IsWow64Process2(GetCurrentProcess(),out app,out os)?os:(ushort)0;
        } catch(EntryPointNotFoundException){return 0;}
    }
    internal static bool WrongArchitecture {
        get {var machine=Machine();return machine!=0&&machine!=X64;}
    }
    static int? Number(RegistryKey hive,string path,string name){
        try{
            using(var key=hive.OpenSubKey(path,false)){
                return key?.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as int?;
            }
        } catch(UnauthorizedAccessException){} catch(System.Security.SecurityException){} catch(IOException){}
        return null;
    }
    internal static string ThumbnailWarning(){
        if(Number(Registry.CurrentUser,Policy,"DisableThumbnails")==1)
            return "A Windows policy has turned off thumbnails. Contact your administrator to allow previews.";
        uint flags=0;
        try{SHGetSettings(ref flags,SsfIconsOnly);}catch(EntryPointNotFoundException){}
        if((flags&IconsOnlyBit)!=0||Number(Registry.CurrentUser,Advanced,"IconsOnly")==1)
            return "Windows is set to show icons only. In File Explorer, go to Options > View and clear the “Always show icons, never thumbnails” check box.";
        return null;
    }
    // A managed PC can require approval for each version's COM classes.
    // This is an advisory only. Never write to policy or approval lists.
    internal static string ExtensionWarning(Registration config){
        if(config==null||Number(Registry.CurrentUser,Policy,"EnforceShellExtensionSecurity")!=1)return null;
        try{
            using(var user=Registry.CurrentUser.OpenSubKey(Approvals,false))
            using(var machine=Registry.LocalMachine.OpenSubKey(Approvals,false)){
                bool Listed(string id)=>user?.GetValue(id,null,RegistryValueOptions.DoNotExpandEnvironmentNames)!=null||
                    machine?.GetValue(id,null,RegistryValueOptions.DoNotExpandEnvironmentNames)!=null;
                bool pictures=Listed(config.Id);
                bool commands=Listed(config.PinId)&&Listed(config.HideId)&&Listed(config.ShowId)&&Listed(config.ClearId);
                if(pictures&&commands)return null;
                var which=pictures?"right-click commands":commands?"folder previews":"folder previews and right-click commands";
                return "Windows only allows approved File Explorer extensions. This may prevent FolderFrame from showing "+which+
                    ". Ask your administrator to review this version of FolderFrame.";
            }
        }catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}catch(IOException){}
        return "Windows only allows approved File Explorer extensions. Ask your administrator to check whether FolderFrame is approved.";
    }
    static string PlatformInfo(){
        int b=Environment.OSVersion.Version.Build;
        var revision=Number(Registry.LocalMachine,@"SOFTWARE\Microsoft\Windows NT\CurrentVersion","UBR");
        ushort m=Machine();
        string machine=m==X64?"x64":m==Arm64?"ARM64":m==0?"architecture unknown":"other CPU";
        return "Windows build "+b.ToString(CultureInfo.InvariantCulture)+
            (revision.HasValue?"."+revision.Value.ToString(CultureInfo.InvariantCulture):"")+" · "+machine+
            (GetSystemMetrics(4096)!=0?" · remote session":"")+
            (b<22000?" · This preview targets Windows 11.":"");
    }

    // Restrict inspection to the two unmodified media samples distributed
    // alongside this copy of Setup. Do not follow a reparse point, hydrate
    // online files or inspect any folder where other items have been added.
    const FileAttributes Skip=FileAttributes.ReparsePoint|FileAttributes.Hidden|
        FileAttributes.Offline|FileAttributes.System|(FileAttributes)0x440000;
    static string Original(string source,string group,string leaf,string expected){
        try{
            var parent=new DirectoryInfo(Path.GetDirectoryName(source));
            if(parent.Root.FullName.Length!=3||new DriveInfo(parent.Root.FullName).DriveType!=DriveType.Fixed)return null;
            var folder=new DirectoryInfo(Path.Combine(parent.FullName,"Samples",group));
            var chain=new Stack<DirectoryInfo>();
            for(var d=folder;d!=null&&d.Parent!=null;d=d.Parent)chain.Push(d);
            while(chain.Count>0){
                var d=chain.Pop();
                if(!d.Exists||(d.Attributes&(Skip&~(FileAttributes.Hidden|FileAttributes.System)))!=0)return null;
            }
            if((folder.Attributes&Skip)!=0)return null;
            using(var entries=folder.EnumerateFileSystemInfos().GetEnumerator()){
                if(!entries.MoveNext()||!String.Equals(entries.Current.Name,leaf,StringComparison.OrdinalIgnoreCase)||
                   (entries.Current.Attributes&(Skip|FileAttributes.Directory))!=0||entries.MoveNext())return null;
            }
            var path=Path.Combine(folder.FullName,leaf);
            using(var fs=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var sha=SHA256.Create()){
                if(fs.Length<1||fs.Length>8*1024*1024||
                   BitConverter.ToString(sha.ComputeHash(fs)).Replace("-","")!=expected)return null;
            }
            return path;
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        return null;
    }

    // Go through the *existing* desktop's Document.Folder.Application.
    // A new Shell.Application namespace can give a different answer from
    // Explorer. Do not fall back to the setup process or registry here.
    static int CountCommands(dynamic broker,string path){
        dynamic folder=broker.NameSpace(Path.GetDirectoryName(path));
        dynamic item=folder.ParseName(Path.GetFileName(path));
        if(item==null||!String.Equals((string)item.Path,path,StringComparison.OrdinalIgnoreCase))return -1;
        dynamic verbs=item.Verbs();
        int count=verbs.Count;
        if(count<1||count>2048)return -1;
        int matched=0;
        for(int i=0;i<count;i++){
            dynamic verb=verbs.Item(i);
            if(verb!=null&&((string)verb.Name??"").Replace("&","")=="Use as folder cover")matched++;
        }
        return matched;
    }
    static uint DesktopOwner(IntPtr hwnd){
        uint pid;
        return hwnd!=IntPtr.Zero&&GetWindowThreadProcessId(hwnd,out pid)!=0?pid:0;
    }
    static string MenuLine(string photo,string video){
        try{
            uint owner=DesktopOwner(GetShellWindow());
            if(owner==0)return "File Explorer · No active desktop was found.";
            dynamic entry=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true));
            dynamic windows=entry.Windows();
            object location=0,root=null;
            int hwnd=0;
            dynamic desktop=windows.FindWindowSW(ref location,ref root,8,out hwnd,1);
            if(desktop==null||DesktopOwner(new IntPtr(hwnd))!=owner)return "File Explorer · Couldn’t verify the current desktop. Try again.";
            dynamic broker=desktop.Document.Folder.Application;
            int p=CountCommands(broker,photo),v=CountCommands(broker,video);
            if(owner!=DesktopOwner(GetShellWindow())||owner!=DesktopOwner(new IntPtr(hwnd)))
                return "File Explorer · The desktop changed. Run the check again.";
            if(p<0||v<0)return "File Explorer · Couldn’t check the right-click menus for the sample files.";
            if(p==1&&v==1)return "File Explorer · The PNG and AVI menus each include “Use as folder cover” once. Look under Show more options.";
            return "File Explorer · The PNG menu returned "+p+" cover commands and the AVI menu returned "+v+". Each menu should have one. Reopen the folder and try again.";
        }catch(Exception){return "File Explorer · Couldn’t read the right-click menus. Try again directly on this PC.";}
    }

    [StructLayout(LayoutKind.Sequential)] struct Size {internal int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct Bitmap {
        internal int Type,Width,Height,Stride;
        internal ushort Planes,Bits;
        internal IntPtr Data;
    }
    [StructLayout(LayoutKind.Sequential)] struct Header {
        internal uint Size;internal int Width,Height;
        internal ushort Planes,Bits;internal uint Compression,ImageSize;
        internal int X,Y;internal uint Used,Important,Color;
    }
    [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ImageFactory {[PreserveSig] int GetImage(Size size,uint options,out IntPtr bitmap);}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHCreateItemFromParsingName(string path,IntPtr bind,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out ImageFactory factory);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr input);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32.dll",ExactSpelling=true)] static extern int GetObjectW(IntPtr bmp,int length,out Bitmap data);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc,IntPtr bitmap,uint start,uint lines,[Out]byte[] data,ref Header header,uint usage);
    // Coordinates are normalized to the published reference thumbnail.
    // Map pixel centers to the bitmap that Windows actually returned.
    static int SampleAt(int coordinate,int side)=>(2*coordinate+1)*side/512;
    static string ImageLine(string photo){
        ImageFactory factory=null;
        IntPtr bmp=IntPtr.Zero,dc=IntPtr.Zero;
        const string unavailable="Preview · Windows couldn’t show a thumbnail for the sample. In File Explorer, try View > Large icons.";
        try{
            Guid iid=typeof(ImageFactory).GUID;
            if(SHCreateItemFromParsingName(Path.GetDirectoryName(photo),IntPtr.Zero,ref iid,out factory)!=0||
               factory==null||factory.GetImage(new Size{X=256,Y=256},8,out bmp)!=0||bmp==IntPtr.Zero)return unavailable;
            Bitmap map;
            if(GetObjectW(bmp,Marshal.SizeOf(typeof(Bitmap)),out map)==0)return unavailable;
            int side=map.Width;
            if(side<32||side>1024||side!=map.Height||map.Bits!=32||map.Planes!=1)
                return "Preview · Couldn’t check the size or format of the thumbnail. Open the sample folder in File Explorer.";
            var info=new Header{Size=40,Width=side,Height=-side,Planes=1,Bits=32};
            var pixels=new byte[checked(side*side*4)];
            dc=CreateCompatibleDC(IntPtr.Zero);
            if(dc==IntPtr.Zero||GetDIBits(dc,bmp,0,(uint)side,pixels,ref info,0)!=side)return unavailable;
            for(int i=0;i<side;i++){
                if(pixels[4*i+3]!=0||pixels[4*((side-1)*side+i)+3]!=0||
                   pixels[4*(i*side)+3]!=0||pixels[4*(i*side+side-1)+3]!=0)
                    return "Preview · The sample has a visible border. Check whether automatic repair is running.";
            }
            // The verified Lake PNG contains a cyan stripe below the normal
            // Windows flap. Allow small differences from scaling and color handling.
            for(int x=96;x<=160;x+=32){
                int i=(SampleAt(174,side)*side+SampleAt(x,side))*4;
                if(pixels[i+3]<240||pixels[i]<pixels[i+2]+32||pixels[i+1]<pixels[i+2]+24)
                    return "Preview · Couldn’t verify the full cover for the Lake folder. Its preview may be hidden or out of date.";
            }
            return "Preview · The "+side.ToString(CultureInfo.InvariantCulture)+
                " px cover for the Lake folder has transparent edges. The bottom of the image is visible.";
        }catch(Exception){return unavailable;}
        finally {
            if(dc!=IntPtr.Zero)DeleteDC(dc);
            if(bmp!=IntPtr.Zero)DeleteObject(bmp);
            if(factory!=null)Marshal.ReleaseComObject(factory);
        }
    }
    static string SetupHint(InstallState state){
        switch(state){
            case InstallState.Ready:return "Off. Turn on FolderFrame to check the samples.";
            case InstallState.UpdateOn:case InstallState.UpdateOff:
                return "Update FolderFrame before checking the samples.";
            case InstallState.ResumeOn:case InstallState.ResumeOff:
                return "Finish updating FolderFrame before checking the samples.";
            case InstallState.Newer:return "Open the newer version of FolderFrame to run this check.";
            case InstallState.Previous:return "Use the original setup file to uninstall the older version of FolderFrame.";
            case InstallState.Repair:return "Setup didn’t finish. Finish uninstalling FolderFrame and try again.";
            default:return "Couldn’t verify the installation. Your files and extensions haven’t changed.";
        }
    }
    static string Collect(Registration config,IntPtr window){
        var lines=new List<string>{"FolderFrame "+Registration.BuildVersion+" · "+PlatformInfo()};
        var screen=DisplayArea.Read(window);
        if(screen!=null)lines.Add(String.Format(CultureInfo.InvariantCulture,
            "Display · {0} × {1} px at {2:0}% · {3} {4} · Work area {5} × {6} px",
            screen.Bounds.Width,screen.Bounds.Height,screen.Dpi*100.0/96,
            screen.Count,screen.Count==1?"monitor":"monitors",screen.Work.Width,screen.Work.Height));
        else lines.Add("Display · Monitor information isn’t available.");
        if(screen!=null&&(screen.WindowAwareness==0||screen.WindowAwareness==1))
            lines.Add("Scaling · Windows is using one scale for this window across displays. Reported sizes may differ from actual sizes. If text looks blurry, check the app’s high DPI settings.");
        if(WrongArchitecture)lines.Add(ArchitectureWarning);
        var warning=ThumbnailWarning();
        lines.Add(warning??"Windows · Thumbnails appear to be enabled. To see them, select Large icons or Extra large icons in File Explorer.");
        var policy=ExtensionWarning(config);
        if(policy!=null)lines.Add(policy);
        var state=config.State();
        if(state!=InstallState.Registered){
            lines.Add("Setup · "+SetupHint(state));
            return String.Join(Environment.NewLine,lines);
        }
        lines.Add("Setup · FolderFrame is on for this account.");
        lines.Add(!config.Automatic()?"Automatic repair · Off or unavailable.":
            config.HelperReady()?"Automatic repair · Running.":
            "Automatic repair · Turned on but not running. Start it here and check Settings > Apps > Startup.");
        if(warning!=null||WrongArchitecture){
            lines.Add("The sample checks were skipped. Review the Windows requirements above and try again.");
        }else{
            var photo=Original(config.Source,"Lake","photo.png","CD3F1025CCAD03C80696B4A862E3566968F0D6491FB68ADDDD28A17FEE9F9440");
            var video=Original(config.Source,"Video","sun.avi","6B2824D58D6E82465B94E11140378C943C554D3BE496F332DB27504BD979AC1B");
            if(photo!=null&&video!=null)lines.Add(MenuLine(photo,video));
            else lines.Add("File Explorer · To check the right-click menus, keep the original Lake and Video samples with FolderFrame-Setup.exe.");
            if(photo!=null)lines.Add(ImageLine(photo));
            else lines.Add("Preview · Couldn’t find an unchanged copy of the Lake sample. Extract the samples again.");
        }
        return String.Join(Environment.NewLine,lines);
    }
    // Each explicit request has its own STA. No UI waits for a slow third-party
    // menu handler. The caller keeps one request at a time, even after a timeout.
    internal static Task<string> Check(Registration config,IntPtr window){
        var completion=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{
            try{completion.TrySetResult(Collect(config,window));}
            catch(Exception ex){completion.TrySetResult("The compatibility check couldn’t finish. "+Messages.Explain(ex));}
        }){IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
