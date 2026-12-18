using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

[assembly: AssemblyTitle("FolderFrame Uninstall")]
[assembly: AssemblyProduct("FolderFrame")]
[assembly: AssemblyVersion(Registration.BuildVersion+".0")]
[assembly: AssemblyFileVersion(Registration.BuildVersion+".0")]

internal static class UninstallApp {
    static string Entry=>Assembly.GetExecutingAssembly().Location;
    static bool OwnLocation(Registration app)=>String.Equals(Entry,app.Helper,StringComparison.OrdinalIgnoreCase);
    static int Remove(Registration app,bool missing,bool fixture){
        if(!OwnLocation(app)||!app.ProductOwned())return 2;
        if(missing){
            // A rename in progress or a temporary loss of access is not an
            // uninstall. Re-read the registration under the setup lock later.
            if(!app.RecoveryRequired())return 3;
            Thread.Sleep(1200);
            if(!app.RecoveryRequired())return 3;
        }else if(!fixture){
            if(!Messages.ConfirmRemoval())return 1223;
        }
        bool refreshed=true;
        Action refresh=fixture?null:(Action)(()=>{refreshed=RefreshWorker.TryRefresh(false);});
        bool removed=app.Uninstall(refresh,missing,restoreSaved:!missing&&!fixture);
        if(!missing&&!fixture){
            if(!removed)Messages.Alert("FolderFrame couldn’t remove files that changed or are still in use. Close other copies of FolderFrame, then try again in Settings > Apps > Installed apps.");
            else if(app.RemovalReset==ResetResult.Unavailable)Messages.Alert(Messages.RestoreFailed);
            else if(!refreshed)Messages.Alert("FolderFrame has been uninstalled. If you still see old previews, close and reopen those File Explorer windows.",false);
        }
        return removed?0:4;
    }

#if DEBUG
    // Test-only route to the compiled helper. No supplied paths, live keys,
    // visible prompts, callbacks or fallback to a real account are allowed.
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]
    static extern int RegLoadAppKey(string path,out SafeRegistryHandle key,int access,int options,int reserved);
    static int Fixture(bool missing){
        var bin=Directory.GetParent(Entry);
        var root=bin?.Parent?.Parent;
        if(root==null||!String.Equals(root.Parent?.FullName,Path.GetTempPath().TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)||
           !Regex.IsMatch(root.Name,@"\Aff-view-[a-f0-9]{32}\z"))return 10;
        for(var d=bin;d!=null;d=d.Parent)if((d.Attributes&FileAttributes.ReparsePoint)!=0)return 11;
        var path=Path.Combine(root.FullName,"view.hiv");
        if(!File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return 12;
        SafeRegistryHandle h;
        if(RegLoadAppKey(path,out h,0xF003F,0,0)!=0)return 13;
        using(h)using(var hive=RegistryKey.FromHandle(h))
        using(var user=hive.OpenSubKey("User",true))using(var machine=hive.OpenSubKey("Machine")){
            if(user==null||machine==null)return 14;
            return Remove(new Registration(user,machine,root.FullName,true),missing,true);
        }
    }
#endif
    [STAThread] static int Main(string[] args){
        if(args.Length!=1)return 1;
        try{
            string option=args[0];
#if DEBUG
            if(option=="--fixture-remove"||option=="--fixture-missing")return Fixture(option=="--fixture-missing");
#endif
            if(option!="--refresh-removed"&&option!="--uninstall"&&option!="--restore-missing")return 1;
            var setup=Registration.Current();
            if(!OwnLocation(setup))return 2;
            using(var id=WindowsIdentity.GetCurrent()){
                if(new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator)){
                    if(option=="--uninstall")Messages.Alert("Sign in with the account you used to turn on FolderFrame. Run the uninstaller without administrator privileges.");
                    return 5;
                }
            }
            if(option=="--refresh-removed")return RefreshWorker.Run(false);
            return Remove(setup,option=="--restore-missing",false);
        }catch(Exception e){
            if(args[0]=="--uninstall")Messages.Alert(Messages.Explain(e));
            return 6;
        }
    }
}
