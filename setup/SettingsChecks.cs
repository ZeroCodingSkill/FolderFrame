#if DEBUG
using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

// Exercised by --test with an application-private hive. The injected refresh
// callback checks state instead of opening or enumerating any Explorer window.
internal sealed partial class Setup {
    static void Check(bool condition,string what) {
        if(!condition)throw new InvalidOperationException("Settings check failed: "+what);
    }
    static void Click(ButtonBase button) {
        Check(button.IsEnabled,"control enabled: "+button.Name);
        if(button is CheckBox box) {
            var peer=new CheckBoxAutomationPeer(box);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
        } else button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,button));
    }
    void CheckComparison(bool on) {
        Check(toggle.IsChecked==on,"switch position");
        Check(before.Source!=null && after.Source!=null && !ReferenceEquals(before.Source,after.Source),"matched views loaded");
        Check(before.Visibility==Visibility.Visible && after.Visibility==Visibility.Visible,"both views present");
        Check(Text("BeforeLabel").Text==T("Before · Windows","적용 전 · Windows","変更前 · Windows") &&
              Text("AfterLabel").Text==T("After · FolderFrame","적용 후 · FolderFrame","変更後 · FolderFrame"),"comparison labels");
    }
    internal static bool VerifyLanguage(Registration isolated) {
        var view=new Setup(isolated,_=>throw new InvalidOperationException("Unexpected refresh."));
        bool on=isolated.State()==InstallState.Registered;
        Check(view.language=="en" && view.picker.SelectedIndex==0 && view.Text("Example").Text=="Example","English first");
        Check(view.toggle.IsChecked==on && view.Text("SwitchState").Text==(on?"On":"Off"),"initial state");
        view.Layout(652);
        view.CheckComparison(on);
        view.picker.SelectedIndex=1;
        Check(isolated.Language()=="ko" && view.Text("Example").Text=="예시","Korean selector");
        view.CheckComparison(on);
        view=new Setup(isolated,_=>false);
        Check(view.language=="ko" && view.picker.SelectedIndex==1 && view.Text("ActionLabel").Text=="FolderFrame 사용","saved choice");
        view.picker.SelectedIndex=0;
        view.CheckComparison(on);
        return isolated.Language()=="en" && view.Text("ActionLabel").Text=="Use FolderFrame";
    }

    void SubmitAndWait() {
        Click(confirm);
        if(!busy)return;
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(10)};
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        timer.Tick+=(s,e)=>{if(!busy || elapsed.ElapsedMilliseconds>10000)frame.Continue=false;};
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Check(!busy,"completion within timeout");
    }

    internal static void VerifyInteractions(Registration isolated) {
        var previous=SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        try {
            int calls=0,resets=0;
            Check(isolated.RefreshAfterConfirmation(true)==ResetResult.Skipped&&
                  isolated.RefreshAfterConfirmation(false)==ResetResult.Skipped,"private tests never use Windows cleanup");
            var view=new Setup(isolated,on=>{
                if(!isolated.CanRefresh(on))throw new InvalidOperationException("Refresh order");
                Interlocked.Increment(ref calls);
                return !on;
            });
            view.resetStored=on=>{
                if(!on||isolated.State()!=InstallState.Registered||calls!=0)
                    throw new InvalidOperationException("Rebuild order");
                Interlocked.Increment(ref resets);
                return ResetResult.Requested;
            };
            view.Layout(652);
            Check(!view.automatic.IsEnabled&&!isolated.Automatic(),"no login companion on launch");
            Check(!view.rebuild.IsEnabled&&resets==0,"no reset on startup");
            Check(view.uninstall.Visibility==Visibility.Collapsed,"no uninstall action before installation");
            Check(view.toggle.Template.FindName("Track",view.toggle)!=null,"switch template");
            Check(view.picker.Template.FindName("PART_Popup",view.picker) is Popup,"language popup");
            var help=view.Find<Expander>("Details");
            double start=view.Layout(652).ActualHeight;
            help.IsExpanded=true;
            Check(view.Layout(652).ActualHeight>start && isolated.State()==InstallState.Ready,"disclosure");
            help.IsExpanded=false;
            Click(view.toggle);
            Check(view.proposal==Change.Enable && isolated.State()==InstallState.Ready && !File.Exists(isolated.Dll),"switch only previews");
            view.CheckComparison(true);
            view.picker.SelectedIndex=1;
            Check(view.confirm.Content.ToString()=="켜고 새로 고침"&&view.rebuild.IsEnabled&&view.rebuild.IsChecked==true&&
                  view.Text("RebuildHelp").Text.Contains("file and folder thumbnails")&&view.proposal==Change.Enable,"English cache scope");
            Check(view.automatic.IsEnabled&&view.automatic.IsChecked==true&&
                  view.Text("AutoHelp").Text.Contains("now and at sign-in"),"automatic repair disclosure");
            Check(view.restoreOnMissing.IsEnabled&&view.restoreOnMissing.IsChecked==true&&
                  view.Text("MissingHelp").Text.Contains("If FolderFrame uninstalls itself")&&
                  view.Text("MissingHelp").Text.Contains("thumbnails for your account"),"automatic removal disclosure");
            Click(view.automatic);
            Check(!isolated.Automatic(),"review does not register a companion");
            Click(view.rebuild);
            Check(view.confirm.Content.ToString()=="켜기"&&resets==0,"opt out without committing");
            Click(view.cancel);
            Check(view.toggle.IsChecked==false && resets==0 && !view.rebuild.IsEnabled && calls==0 && isolated.State()==InstallState.Ready,"cancel enable");
            view.CheckComparison(false);
            view.picker.SelectedIndex=0;
            Click(view.toggle);
            view.SubmitAndWait();
            view.CheckComparison(true);
            Check(isolated.State()==InstallState.Registered && calls==1 && view.deferred && view.error==null,"confirm enable and deferred refresh");
            Check(isolated.Automatic()&&view.autoOn&&!view.autoFailed&&!view.automatic.IsEnabled,"private companion confirmed");
            Check(resets==1&&view.resetResult==ResetResult.Requested&&!view.rebuild.IsEnabled,"exactly one after registration");
            Check(view.uninstall.Visibility==Visibility.Visible&&view.uninstall.IsEnabled,"uninstall available while on");
            Click(view.uninstall);
            Check(view.proposal==Change.Uninstall&&!view.toggle.IsEnabled&&view.confirm.Content.ToString()=="Uninstall and refresh"&&
                  isolated.State()==InstallState.Registered,"review uninstall without changing Explorer");
            view.picker.SelectedIndex=1;
            Check(view.confirm.Content.ToString()=="제거 후 미리 보기 새로 고침"&&isolated.Language()=="ko"&&view.rebuild.IsChecked==true,"translate removal confirmation");
            Click(view.rebuild);
            Check(view.confirm.Content.ToString()=="제거"&&resets==1&&view.Text("RebuildHelp").Text.Contains("skip"),"opt out without committing");
            Click(view.cancel);
            Check(view.Registered&&view.toggle.IsEnabled&&calls==1&&isolated.Language()=="ko","cancel uninstall keeps settings");
            view.picker.SelectedIndex=0;
            Click(view.toggle);
            Check(view.proposal==Change.Disable && isolated.State()==InstallState.Registered,"preview disable");
            view.CheckComparison(false);
            Click(view.cancel);
            view.CheckComparison(true);
            Check(view.toggle.IsChecked==true && calls==1,"cancel disable");
            using(var lockFile=new FileStream(isolated.Dll,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                Click(view.toggle);
                view.SubmitAndWait();
                Check(!isolated.Automatic()&&!File.Exists(Path.Combine(Path.GetDirectoryName(isolated.Dll),Registration.AutoFile)),
                      "disabling removes companion even if provider is busy");
                Check(view.Cleanup && !view.toggle.IsEnabled && isolated.State()==InstallState.Ready && calls==2&&resets==1,"locked removal");
            }
            Click(view.confirm);
            Check(view.proposal==Change.Cleanup && File.Exists(isolated.Dll),"preview cleanup");
            view.SubmitAndWait();
            Check(!File.Exists(isolated.Dll) && !view.Cleanup && view.toggle.IsEnabled && view.removed && calls==2,"finish removal");
            Click(view.toggle);
            Click(view.toggle);
            Check(view.proposal==Change.None && !File.Exists(isolated.Dll),"reverse switch without committing");
            Click(view.toggle);
            isolated.Install();
            Click(view.confirm);
            Check(view.Registered && view.proposal==Change.None && calls==2&&resets==1,"another setup committed first");
            Click(view.toggle);
            view.SubmitAndWait();
            view.CheckComparison(false);
            Check(isolated.State()==InstallState.Ready && view.removed && !File.Exists(isolated.Dll) && calls==3,"normal removal");
            var demoView=new Setup(null,null,"en",true);
            Click(demoView.toggle);
            demoView.SubmitAndWait();
            demoView.picker.SelectedIndex=1;
            Check(!demoView.automatic.IsEnabled&&!isolated.Automatic(),"no companion for demo");
            Check(demoView.Registered && isolated.Language()=="en" && calls==3&&!demoView.rebuild.IsEnabled&&resets==1,"demo mode");
            Click(demoView.toggle);
            demoView.SubmitAndWait();
            Check(demoView.Ready && !File.Exists(isolated.Dll),"demo restore");
            Check(demoView.uninstall.Visibility==Visibility.Collapsed&&view.uninstall.IsEnabled&&
                isolated.ProductOwned()&&File.Exists(isolated.Helper),"off keeps the uninstaller");
            view.picker.SelectedIndex=1;
            Click(view.uninstall);
            Check(view.rebuild.IsEnabled&&view.rebuild.IsChecked==true&&isolated.MissingResetChoice()==false,"offer restoration when off");
            view.SubmitAndWait();
            Check(!isolated.ProductOwned()&&!File.Exists(isolated.Helper)&&isolated.Language()=="en"&&view.uninstalled&&!isolated.MissingResetChoice().HasValue&&
                view.uninstall.Visibility==Visibility.Collapsed&&calls==3,"uninstall while off clears preferences");
            var cleanView=new Setup(isolated,on=>{
                if(!isolated.CanRefresh(on))throw new InvalidOperationException("Uninstall refresh order");
                Interlocked.Increment(ref calls);
                return true;
            });
            Check(cleanView.language=="en"&&cleanView.Ready,"fresh state after uninstall");
            cleanView.resetStored=on=>{Interlocked.Increment(ref resets);return ResetResult.Unavailable;};
            Click(cleanView.toggle);
            Click(cleanView.rebuild);
            Check(cleanView.confirm.Content.ToString()=="Turn on","explicit opt-out");
            cleanView.SubmitAndWait();
            Check(resets==1&&cleanView.Registered&&calls==4,"opt-out still refreshes visible folders only");
            Click(cleanView.uninstall);
            cleanView.SubmitAndWait();
            Check(cleanView.uninstalled&&!isolated.ProductOwned()&&!isolated.Removable()&&
                  !File.Exists(isolated.Helper)&&!File.Exists(isolated.Dll)&&calls==5&&resets==1,"uninstall while active restores views once");
            Click(cleanView.toggle);
            cleanView.SubmitAndWait();
            Check(resets==2&&cleanView.Registered&&cleanView.Text("Footnote").Text.Contains("couldn’t refresh")&&
                  calls==6,"unavailable cache service cannot break setup");
            Click(cleanView.uninstall);
            cleanView.SubmitAndWait();
            Check(calls==7&&resets==2&&cleanView.uninstalled,"no repeat during uninstall");
        } finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    internal static void VerifyBlocked(Registration isolated) {
        var view=new Setup(isolated,_=>throw new InvalidOperationException("Unexpected refresh."));
        Check(!view.toggle.IsEnabled && view.Find<Border>("Notice").Visibility==Visibility.Visible,"problem visible");
        Check(view.confirm.IsEnabled==isolated.Removable(),"only own components are removable");
        view.Layout(380);
    }
}
#endif
