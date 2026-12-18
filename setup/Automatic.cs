using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Microsoft.Win32;

// Separate from the provider transaction. An unavailable startup slot must
// not break previews, roll back a committed upgrade or retain an old EXE.
internal sealed partial class Registration {
    internal const string AutoFile="FolderFrame-Refresh.exe";
    internal const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string RunValue="FolderFrame";
    string AutoReceipt=>"AutoRefreshSHA256."+Version;
    string AutoPath=>Path.Combine(Bin,AutoFile);
    string AutoCommand=>"\""+AutoPath+"\" --watch";
    bool HasAutomaticFeature=>new System.Version(Version)>=new System.Version(0,5,8);

    string AutoSavedHash(){
        if(!HasAutomaticFeature)return null;
        using(var pref=user.OpenSubKey(Preference)){
            var value=Value(pref,AutoReceipt);
            return HashForm(value)&&pref.GetValueKind(AutoReceipt)==RegistryValueKind.String?value:null;
        }
    }
    string AutoHash(){
#if !FF_REMOVAL
        if(previous==null)return automaticDigest.Value;
#endif
        // The verified removal component can remove only this fixed path,
        // using the digest that setup recorded before publishing the file.
        return AutoSavedHash();
    }
    bool OwnAutoReceipt(){
        var saved=AutoSavedHash();
        return saved!=null&&saved==AutoHash();
    }
    bool ExactCommand(RegistryKey key)=>Same(Value(key,RunValue),AutoCommand)&&
                                       key.GetValueKind(RunValue)==RegistryValueKind.String;
    internal bool Automatic(){
        using(var key=user.OpenSubKey(RunKey))
            return ExactCommand(key)&&OwnAutoReceipt()&&MatchesFile(AutoPath,AutoFile);
    }
    bool WaitForStop(){
        if(isolated)return true;
        Mutex guard;
        if(!Mutex.TryOpenExisting(@"Local\FolderFrame.Views."+Version,out guard))return true;
        using(guard){
            try{
                if(!guard.WaitOne(3000))return false;
            }catch(AbandonedMutexException){}
            guard.ReleaseMutex();
        }
        return true;
    }
    bool StopAutomatic(){
        if(!HasAutomaticFeature)return true;
        try{
            // Do not consume a startup value or file belonging to another
            // application, even if it happens to share our display name.
            bool owner=OwnAutoReceipt();
            using(var key=user.OpenSubKey(RunKey)){
                if(ExactCommand(key)){
                    if(!owner&&!ProductOwned())return false;
                    using(var write=user.OpenSubKey(RunKey,true)){
                        if(ExactCommand(write))write.DeleteValue(RunValue,false);
                    }
                }
            }
            if(!owner)return true;
            if(!WaitForStop()||!RemoveComponent(AutoFile))return false;
            using(var pref=user.OpenSubKey(Preference,true)){
                if(pref!=null&&OwnAutoReceipt())pref.DeleteValue(AutoReceipt,false);
            }
            DropEmpty(Preference);
            return !OwnAutoReceipt();
        }catch(Exception){return false;}
    }
#if !FF_REMOVAL
    // A startup entry is a preference, not proof of a running helper. Read
    // the same ready event the shipping watcher owns in this logon session.
    internal bool HelperReady(){
        try{
            EventWaitHandle ready;
            if(!EventWaitHandle.TryOpenExisting(@"Local\FolderFrame.Ready."+Version,out ready))return false;
            using(ready)return ready.WaitOne(0);
        }catch(Exception){return false;}
    }
    internal bool OfferPreviousAutomatic(){
        try{
            var old=ReadPlan()?.Old;
            return old!=null&&(!old.HasAutomaticFeature||old.Automatic());
        }catch(Exception){return false;}
    }
    // An explicit retry is only for a complete, already enabled installation.
    // Never repair a missing Run entry, stage files or change a preference here.
    internal bool StartConfigured(){
        if(isolated||previous!=null)return false;
        try{
            using(var guard=new ChangeGuard(Bin)){
                if(!CanRefresh(true)||HasUpdateRecord()||!Automatic())return false;
                using(var pinned=PinComponent(AutoFile,false))
                    return Automatic()&&StartAutomatic();
            }
        }catch(Exception){return false;}
    }
    bool StartAutomatic(){
        if(isolated)return true; // Test hives must never start a real login app.
        using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\FolderFrame.Ready."+Version)){
            if(ready.WaitOne(0))return true;
            var info=new ProcessStartInfo(AutoPath,"--watch"){
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                WorkingDirectory=Environment.SystemDirectory
            };
            using(var p=Process.Start(info)){
                if(p==null)return false;
                return ready.WaitOne(5500)&&(!p.HasExited||p.ExitCode==0);
            }
        }
    }
    // Invoked only after confirming enable/update with automatic repair on.
    // A failed companion launch leaves the main extension usable.
    internal bool EnableAutomatic(){
        try{
            using(var guard=new ChangeGuard(Bin)){
                if(previous!=null||!CanRefresh(true)||HasUpdateRecord()||
                   AutoCommand.Length>=260||Same(Source,AutoPath))return false;
                string digest=AutoHash();
                bool owned=OwnAutoReceipt();
                if(!owned&&Present(AutoPath))return false;
                using(var pref=user.CreateSubKey(Preference))
                using(var key=user.CreateSubKey(RunKey)){
                    if(!owned&&pref.GetValue(AutoReceipt,null,RegistryValueOptions.DoNotExpandEnvironmentNames)!=null)
                        return false;
                    if(key.GetValue(RunValue,null,RegistryValueOptions.DoNotExpandEnvironmentNames)!=null&&
                       (!owned||!ExactCommand(key)))return false;
                    bool complete=false;
                    try{
                        ValidateLocal(Bin);
                        if(!owned)pref.SetValue(AutoReceipt,digest,RegistryValueKind.String);
                        Stage(AutoFile,owned,null);
                        using(var pinned=PinComponent(AutoFile,false)){
                            if(!OwnAutoReceipt()||!CanRefresh(true))return false;
                            if(key.GetValue(RunValue,null,RegistryValueOptions.DoNotExpandEnvironmentNames)==null)
                                key.SetValue(RunValue,AutoCommand,RegistryValueKind.String);
                            if(!ExactCommand(key)||!StartAutomatic())return false;
                            complete=Automatic();
                            return complete;
                        }
                    }finally{if(!complete)StopAutomatic();}
                }
            }
        }catch(Exception){return false;}
    }
#endif
}
