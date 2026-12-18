using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: System.Reflection.AssemblyTitle("FolderFrame Setup")]
[assembly: System.Reflection.AssemblyProduct("FolderFrame")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: System.Reflection.AssemblyDescription("Local folder previews for Windows 11")]
[assembly: System.Reflection.AssemblyVersion(Registration.BuildVersion+".0")]
[assembly: System.Reflection.AssemblyFileVersion(Registration.BuildVersion+".0")]
[assembly: System.Reflection.AssemblyInformationalVersion(Registration.BuildVersion+"-preview")]

internal sealed partial class Setup {
    enum Change { None, Enable, Disable, Cleanup, Uninstall, Update }
    readonly Window ui;
    readonly Registration registration;
    readonly Func<bool,bool> refreshViews;
    readonly bool demo;
    readonly string setupName;
    readonly CheckBox toggle,rebuild,automatic,restoreOnMissing;
    bool autoOn,autoFailed;
    bool? missingChoice;
    bool OfferAutomatic=>!demo&&(proposal==Change.Enable||(proposal==Change.Update&&UpdateOn));
    Func<bool,ResetResult> resetStored;
    ResetResult resetResult;
    bool OfferReset=>!demo&&(proposal==Change.Enable ||
        (proposal==Change.Update && UpdateOn && (fromVersion=="0.5.1"||fromVersion=="0.5.2"||fromVersion=="0.5.3")) ||
        (proposal==Change.Disable && Registered) || (proposal==Change.Uninstall && uninstallable));
    readonly ComboBox picker;
    readonly Button cancel, confirm, uninstall;
    readonly Image before,after;
    readonly FolderExample example=FolderExample.Current.Value;
    InstallState state;
    Change proposal;
    string language;
    bool busy, removable, pendingFile, removed, deferred, rendering, unknown;
    bool uninstallable,uninstalled;
    string error,fromVersion,thumbnailWarning,extensionWarning;
    string WindowsWarning=>thumbnailWarning==null?extensionWarning:
        extensionWarning==null?thumbnailWarning:thumbnailWarning+"\n"+extensionWarning;
    bool updated,oldFiles;

    bool UpdateOn=>state==InstallState.UpdateOn||state==InstallState.ResumeOn;
    bool UpdateReady=>UpdateOn||state==InstallState.UpdateOff||state==InstallState.ResumeOff;
    bool Resume=>state==InstallState.ResumeOn||state==InstallState.ResumeOff;
    bool Registered => state==InstallState.Registered;
    bool Ready => state==InstallState.Ready;
    bool Cleanup => !unknown && removable && !Registered && !UpdateReady && state!=InstallState.Newer;
    bool CanSwitch => !busy && !startingRepair && !unknown && !pendingFile &&
        (Registered||(Ready&&!Compatibility.WrongArchitecture));
    bool PreviewOn => UpdateOn||proposal==Change.Enable || (proposal==Change.None && Registered);

    // Each label must supply all three translations. Explorer commands and
    // diagnostic text are deliberately independent of the settings language.
    string T(string english,string korean,string japanese)=>
        language=="ja"?japanese:language=="ko"?korean:english;
    void SetDisplayLanguage(string code) {
        language=Registration.IsLanguage(code)?code:"en";
        ui.Language=XmlLanguage.GetLanguage(T("en-US","ko-KR","ja-JP"));
        ui.FontFamily=new FontFamily(language=="ja"?
            "Segoe UI Variable Text, Segoe UI, Yu Gothic UI, Meiryo UI, MS Gothic":
            "Segoe UI Variable Text, Segoe UI, Malgun Gothic, Yu Gothic UI, Meiryo UI");
    }
    TControl Find<TControl>(string key)=>(TControl)ui.FindName(key);
    TextBlock Text(string key)=>Find<TextBlock>(key);
    static Visibility Visible(bool value)=>value?Visibility.Visible:Visibility.Collapsed;
    static BitmapSource Picture(string name) {
        using(var s=new MemoryStream(Registration.Resource(name))) {
            var frame=new PngBitmapDecoder(s,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad).Frames[0];
            frame.Freeze();
            return frame;
        }
    }

    // A null registration is an in-memory preview. It has no installer, language
    // store or refresh callback, even when the preview's switch is confirmed.
    Setup(Registration source,Func<bool,bool> refresh,string languageCode="en",bool demoMode=false) {
        if((source==null)!=(refresh==null))throw new ArgumentException("Inconsistent settings mode.");
        registration=source;
        setupName=Path.GetFileName(source?.Source??"FolderFrame-Setup.exe");
        refreshViews=refresh;
        demo=demoMode;
        using(var x=new MemoryStream(Registration.Resource("Setup.xaml")))ui=(Window)XamlReader.Load(x);
        ui.Icon=Picture("icon.png");
        toggle=Find<CheckBox>("Enable");
        rebuild=Find<CheckBox>("Rebuild");
        automatic=Find<CheckBox>("Automatic");
        restoreOnMissing=Find<CheckBox>("RestoreOnMissing");
        if(source!=null&&!demoMode)resetStored=source.RefreshAfterConfirmation;
        picker=Find<ComboBox>("LanguagePicker");
        cancel=Find<Button>("Cancel");
        confirm=Find<Button>("Confirm");
        uninstall=Find<Button>("Uninstall");
        // One matched pair stays visible regardless of the proposed or saved state.
        before=Find<Image>("BeforeImage");
        after=Find<Image>("AfterImage");
        before.Source=example.Before;
        after.Source=example.After;
        ApplyTheme(false,false);
        state=InstallState.Ready;
        try {
            languageCode=source?.Language()??languageCode;
            ReadState();
        } catch(Exception e) { Failure(e); }
        SetDisplayLanguage(languageCode);

        rebuild.Checked+=(s,e)=>{if(!rendering&&!busy)RenderNotice();};
        rebuild.Unchecked+=(s,e)=>{if(!rendering&&!busy)RenderNotice();};
        toggle.Checked+=(s,e)=>SelectChange();
        toggle.Unchecked+=(s,e)=>SelectChange();
        cancel.Click+=(s,e)=>Cancel();
        confirm.Click+=(s,e)=>Accept();
        uninstall.Click+=(s,e)=>{
            if(!busy&&Recheck()&&uninstallable)Review(Change.Uninstall);
        };
        picker.SelectionChanged+=(s,e)=>SelectLanguage();
        ui.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Escape && !picker.IsDropDownOpen && !busy && proposal!=Change.None) {
                e.Handled=true;
                Cancel();
            }
        };
        ui.Closing+=(s,e)=>{if(busy)e.Cancel=true;};
        ui.Activated+=(s,e)=>{if(!busy && !startingRepair && registration!=null) Recheck();};
        Find<Expander>("Details").Expanded+=(s,e)=>Reveal((FrameworkElement)s);
        PrepareCompatibility();
        Render();
    }

    void ReadState() {
        if(registration==null)return;
        var current=registration.SettingsState(out bool canRemove);
        state=current;
        fromVersion=UpdateReady?registration.UpdateFrom():null;
        removable=canRemove;
        autoOn=Registered&&registration.Automatic();
        missingChoice=registration.MissingResetChoice();
        autoRunning=autoOn&&registration.HelperReady();
        thumbnailWarning=demo?null:Compatibility.ThumbnailWarning();
        extensionWarning=demo?null:Compatibility.ExtensionWarning(registration);
        uninstallable=!UpdateReady&&current!=InstallState.Newer&&current!=InstallState.Previous&&
            (canRemove||registration.HasUninstallFiles());
        unknown=false;
        if(!canRemove || !Ready)pendingFile=false;
    }

    // If another copy of Setup or another handler changed the selection, no
    // action from the old screen should be submitted against the new state.
    bool Recheck() {
        var previous=state;
        var prior=fromVersion;
        var priorWarning=thumbnailWarning;
        var priorExtensionWarning=extensionWarning;
        var priorChoice=missingChoice;
        bool oldAuto=autoOn,oldRunning=autoRunning;
        bool oldRemovable=removable,oldUnknown=unknown,oldUninstall=uninstallable;
        try { ReadState(); }
        catch(Exception e) { Failure(e);Render();return false; }
        if(previous==state && prior==fromVersion && oldRemovable==removable && oldUninstall==uninstallable &&
           oldAuto==autoOn && oldRunning==autoRunning && priorWarning==thumbnailWarning &&
           priorExtensionWarning==extensionWarning && priorChoice==missingChoice && !oldUnknown)return true;
        ClearReport();
        proposal=Change.None;
        error=null;
        resetResult=ResetResult.Skipped;
        deferred=removed=uninstalled=updated=oldFiles=false;
        Render();
        return false;
    }

    void Failure(Exception e) {
        proposal=Change.None;
        error=Messages.Explain(e);
        try { ReadState(); }
        catch { unknown=true;removable=uninstallable=false;state=InstallState.Conflict; }
    }

    void SelectLanguage() {
        if(rendering || busy || startingRepair)return;
        string next=picker.SelectedValue as string;
        if(!Registration.IsLanguage(next)||language==next)return;
        try {
            registration?.SetLanguage(next);
            SetDisplayLanguage(next);
        } catch(Exception e) { Failure(e); }
        Render();
    }

    void SelectChange() {
        if(rendering || busy)return;
        bool next=toggle.IsChecked==true;
        if(!Recheck() || !CanSwitch) { Render();return; }
        if(next==Registered) { Cancel();return; }
        Review(next?Change.Enable:Change.Disable);
    }

    void Review(Change change) {
        error=null;
        proposal=change;
        // The labeled confirmation applies to this transition only. An
        // update while off, demo, ordinary launch and cleanup cannot opt in.
        automatic.IsChecked=OfferAutomatic&&(change!=Change.Update||registration==null||registration.OfferPreviousAutomatic());
        restoreOnMissing.IsChecked=OfferAutomatic&&missingChoice!=false;
        rebuild.IsChecked=OfferReset&&(change==Change.Uninstall||
            ((change==Change.Enable||change==Change.Update)&&WindowsWarning==null));
        Render();
        Reveal(Find<Border>("Notice"));
    }

    void Cancel() {
        if(busy)return;
        proposal=Change.None;
        Render();
        if(toggle.IsEnabled)toggle.Focus();
        else if(confirm.IsVisible)confirm.Focus();
    }

    // All registration work is reached through the explicit confirmation
    // button. Changing the switch, help or language never calls this path.
    async void Accept() {
        if(busy || startingRepair || !Recheck() || (UpdateReady&&Compatibility.WrongArchitecture))return;
        if(proposal==Change.None) {
            if(UpdateReady)Review(Change.Update);
            else if(Cleanup)Review(Change.Cleanup);
            return;
        }
        if(proposal==Change.Update ? !UpdateReady : proposal==Change.Uninstall ? !uninstallable :
           proposal==Change.Cleanup ? !Cleanup : !CanSwitch) { Cancel();return; }
        var change=proposal;
        var priorState=state;
        bool resumeOn=UpdateOn;
        bool on=change==Change.Enable;
        bool reset=OfferReset && rebuild.IsChecked==true && rebuild.IsEnabled && resetStored!=null;
        bool enabling=on || (change==Change.Update&&resumeOn);
        bool watch=OfferAutomatic&&automatic.IsEnabled&&automatic.IsChecked==true;
        bool restoreLater=OfferAutomatic&&restoreOnMissing.IsEnabled&&restoreOnMissing.IsChecked==true;
        autoFailed=false;
        busy=true;
        resetResult=ResetResult.Skipped;
        deferred=removed=uninstalled=updated=oldFiles=false;
        Render();
        try {
            bool refreshed=true,clean=true;
            if(registration==null) {
                state=on?InstallState.Registered:InstallState.Ready;
                removable=on;
            } else {
                await Task.Run(()=>{
                    if(change==Change.Update) {
                        clean=registration.Update(priorState,restoreOnMissing:restoreLater);
                        // Refresh only after the version transition has committed.
                    } else if(on) {
                        registration.Install(restoreOnMissing:restoreLater);
                    } else if(change==Change.Uninstall) {
                        clean=registration.Uninstall(()=>{refreshed=refreshViews(false);},restoreSaved:reset);
                        resetResult=registration.RemovalReset;
                    } else {
                        clean=registration.Remove(()=>{refreshed=refreshViews(false);});
                    }
                    if(change!=Change.Uninstall&&reset&&(enabling||clean)){
                        try{resetResult=resetStored(enabling);}
                        catch(Exception){resetResult=ResetResult.Unavailable;}
                    }
                    if(enabling)refreshed=refreshViews(true);
                    if(watch)autoFailed=!registration.EnableAutomatic();
                });
            }
            updated=change==Change.Update;
            oldFiles=updated&&!clean;
            pendingFile=!updated&&!clean;
            removed=!on && clean && !updated;
            uninstalled=change==Change.Uninstall && clean;
            if(change==Change.Uninstall && !clean)
                error="Some files are still in use. Close other copies of FolderFrame and try uninstalling again. Any files that changed have been kept.";
            deferred=!refreshed;
            ReadState();
        } catch(Exception e) { Failure(e); }
        finally {
            busy=false;
            proposal=Change.None;
            Render();
            if(toggle.IsEnabled)toggle.Focus();
            else if(confirm.IsVisible)confirm.Focus();
        }
    }

    void Render() {
        rendering=true;
        try {
            ui.Title="FolderFrame   "+Registration.BuildVersion+T(" Preview"," 미리 보기"," プレビュー版")+
                (demo?T("  ·  Demo","  ·  체험 모드","  ·  デモ"):"");
            Text("Demo").Text=T("Demo","체험 모드","デモ");
            Text("Demo").Visibility=Visible(demo);
            Text("ActionLabel").Text=T("Use FolderFrame","FolderFrame 사용","FolderFrame を使用する");
            Text("Scope").Text=T("Show full previews for all local folders in this account",
                "이 계정의 모든 로컬 폴더에서 표지 이미지 전체를 볼 수 있습니다.","このアカウントのすべてのローカル フォルダーで、カバー画像全体を表示します。");
            bool on=PreviewOn;
            toggle.IsChecked=on;
            toggle.IsEnabled=CanSwitch&&proposal!=Change.Uninstall;
            string status=on?T("On","켬","オン"):T("Off","끔","オフ");
            Text("SwitchState").Text=busy?T("Saving…","저장 중…","保存中…"):
                UpdateReady?status:
                proposal==Change.Enable || proposal==Change.Disable || proposal==Change.Uninstall?T("Pending","확인 대기 중","確認待ち"):
                unknown || !(Ready||Registered)?T("Unavailable","사용할 수 없음","使用不可"):status;
            AutomationProperties.SetName(toggle,Text("ActionLabel").Text);
            AutomationProperties.SetHelpText(toggle,T(
                "Review your changes before applying them to all local folders in this account.",
                "변경 내용을 확인한 후 이 계정의 모든 로컬 폴더에 적용할 수 있습니다.",
                "変更内容を確認してから、このアカウントのすべてのローカル フォルダーに適用できます。"));
            Text("Location").Text=T("This PC","내 PC","PC");
            Text("Album").Text=T("Wallpapers","배경 화면","壁紙");
            Text("Example").Text=T("Example","예시","表示例");
            Text("BeforeLabel").Text=T("Before · Windows","적용 전 · Windows","変更前 · Windows");
            Text("AfterLabel").Text=T("After · FolderFrame","적용 후 · FolderFrame","変更後 · FolderFrame");
            AutomationProperties.SetName(before,T("Before. The front of the folder covers part of the image.",
                "적용 전. 이미지 아래쪽이 폴더 앞면에 가려져 있습니다.","変更前。画像の下部がフォルダーに隠れています。"));
            AutomationProperties.SetName(after,T("After. You can see the entire image on the same folder.",
                "적용 후. 같은 폴더에 이미지 전체가 표시됩니다.","変更後。同じフォルダーで画像全体を確認できます。"));
            Text("LanguageLabel").Text=T("App language","앱 표시 언어","アプリの表示言語");
            picker.SelectedValue=language;
            picker.IsEnabled=!busy&&!startingRepair;
            AutomationProperties.SetName(picker,Text("LanguageLabel").Text);
            uninstall.Content=T("Uninstall…","앱 제거…","アンインストール…");
            uninstall.Visibility=Visible(uninstallable&&!unknown&&proposal==Change.None);
            uninstall.IsEnabled=!busy&&!startingRepair&&proposal==Change.None;
            AutomationProperties.SetName(uninstall,T("Uninstall FolderFrame","FolderFrame 제거","FolderFrame をアンインストールする"));
            var details=Find<Expander>("Details");
            details.Header=T("Folder covers in File Explorer","폴더 표지 및 미리 보기","フォルダーのカバーとプレビュー");
            details.Tag=T("Choose a cover or hide a folder preview","파일 탐색기에서 표지를 선택하거나 미리 보기를 숨길 수 있습니다.","エクスプローラーでカバーを選択したり、プレビューを非表示にしたりできます。");
            AutomationProperties.SetName(details,(string)details.Header);
            AutomationProperties.SetHelpText(details,(string)details.Tag);
            Text("Rules").Text=T(
                "Right-click a photo, video, or folder and select Show more options.\n\n"+
                "To use a photo or video as the cover for its folder, select “Use as folder cover”.\n"+
                "To hide or show a folder’s cover, select “Hide folder preview” or “Show folder preview”. File thumbnails stay visible.\n\n"+
                "To let FolderFrame pick the cover again, right-click the folder and select “Choose automatically”. FolderFrame looks for photos first, then videos or documents, then text files.",
                "사진, 동영상 또는 폴더를 마우스 오른쪽 단추로 클릭한 다음 [추가 옵션 표시]를 선택하세요.\n\n"+
                "사진이나 동영상을 폴더 표지로 사용하려면 [Use as folder cover]를 선택하세요.\n"+
                "폴더 미리 보기를 숨기려면 [Hide folder preview]를, 다시 표시하려면 [Show folder preview]를 선택하세요. 폴더 안의 파일은 계속 미리 볼 수 있습니다.\n\n"+
                "폴더에서 [Choose automatically]를 선택하면 표지가 다시 자동으로 지정됩니다. 사용할 수 있는 사진이 없으면 동영상이나 문서, 텍스트 파일 순으로 확인합니다.",
                "写真、ビデオ、またはフォルダーを右クリックし、[その他のオプションを確認] を選択します。\n\n"+
                "写真やビデオをフォルダーのカバーに設定するには、[Use as folder cover] を選択します。\n"+
                "フォルダーのプレビューを非表示にするには [Hide folder preview] を、再び表示するには [Show folder preview] を選択します。フォルダー内のファイルのサムネイルは引き続き表示されます。\n\n"+
                "カバーの自動選択に戻すには、フォルダーのメニューで [Choose automatically] を選択します。写真が優先され、次にビデオまたはドキュメント、最後にテキスト ファイルが使用されます。");
            RenderNotice();
            RenderFooter();
            RenderCompatibility();
        } finally { rendering=false; }
    }

    void RenderNotice() {
        string title=null,message=null,button=null;
        bool review=proposal!=Change.None && !busy;
        bool localizedTitle=review||busy;
        if(busy) {
            title=T("Applying changes…","변경 내용 적용 중…","変更を適用しています…");
            message="This may take a few seconds.";
        } else if(review) {
            if(proposal==Change.Update) {
                title=T("Update to FolderFrame "+Registration.BuildVersion+"?",
                    "FolderFrame을 "+Registration.BuildVersion+" 버전으로 업데이트하시겠습니까?",
                    "FolderFrame をバージョン "+Registration.BuildVersion+" に更新しますか?");
                message="Your settings will carry over. Keep this copy of "+setupName+" here. Once the update is complete, you can delete the previous copy.";
                button=Resume?T("Resume update","업데이트 재개","更新の再開"):T("Update","업데이트","更新");
            } else if(proposal==Change.Enable) {
                title=T("Turn on FolderFrame?","FolderFrame을 켜시겠습니까?","FolderFrame をオンにしますか?");
                message="Add folder previews and right-click commands to File Explorer for your account.\n"+
                    "Keep "+setupName+" here. Moving or deleting it may uninstall FolderFrame and clear your cover choices.";
                button=T("Turn on","켜기","オンにする");
            } else if(proposal==Change.Disable) {
                title=T("Turn off FolderFrame?","FolderFrame을 끄시겠습니까?","FolderFrame をオフにしますか?");
                message="Windows will manage folder previews again. FolderFrame commands will disappear, and hidden previews may reappear. Your cover choices will be saved.";
                button=T("Turn off","끄기","オフにする");
            } else if(proposal==Change.Uninstall) {
                title=T("Uninstall FolderFrame?","FolderFrame을 제거하시겠습니까?","FolderFrame をアンインストールしますか?");
                message="This removes FolderFrame commands, cover choices, and app settings. Windows may show previews you’ve hidden. Your files and "+setupName+" will stay where they are.";
                button=T("Uninstall","제거","アンインストール");
            } else {
                title=T("Finish uninstalling FolderFrame?","FolderFrame 제거를 완료하시겠습니까?","FolderFrame のアンインストールを完了しますか?");
                message="Only files and settings that belong to this version of FolderFrame will be removed.";
                button=T("Finish uninstalling","제거 완료","アンインストールの完了");
            }
            if(proposal==Change.Enable||(proposal==Change.Update&&UpdateOn))
                message+="\n\nThe preview extension runs in File Explorer. If it fails, File Explorer may stop responding."+
                    (WindowsWarning==null?"":"\n"+WindowsWarning);
            if(demo)message="You can try the switch in this demo. FolderFrame won’t install anything or save your settings.";
        } else if(error!=null || unknown) {
            title="FolderFrame couldn’t complete the request";
            message=error??"Close and reopen FolderFrame to check your installation.";
        } else if((UpdateReady||Ready)&&!Cleanup&&Compatibility.WrongArchitecture) {
            title="This version requires Windows 11 on an x64 PC";
            message=Compatibility.ArchitectureWarning;
        } else if(UpdateReady) {
            localizedTitle=Resume;
            title=Resume?T("Resume your update","업데이트 재개","更新の再開"):
                "FolderFrame "+fromVersion+"  →  "+Registration.BuildVersion;
            message=(UpdateOn?"FolderFrame will stay on. ":"FolderFrame will stay off. ")+
                "Your cover choices, hidden previews, and app language will stay the same. Keep the previous copy of FolderFrame until the update is complete.";
        } else if(state==InstallState.Newer) {
            title="A newer version of FolderFrame is installed";
            message="Open the newer version to manage folder previews.";
        } else if(state==InstallState.Previous) {
            title="Uninstall the older version first";
            message="Open the copy of FolderFrame you used to install the older version and select Uninstall.";
        } else if(state==InstallState.Conflict) {
            title="FolderFrame can’t change folder previews";
            message="Another extension may be using folder previews, or a FolderFrame file may have changed. Check your installation and try again.";
        } else if(state==InstallState.Repair) {
            title="Setup didn’t finish";
            message="Finish uninstalling FolderFrame before you turn it on again.";
        } else if(Cleanup) {
            title="FolderFrame couldn’t remove all its files";
            message="A file may still be in use. If the problem continues, sign out of Windows, sign back in, and reopen FolderFrame to finish uninstalling it.";
        } else if(!demo&&registration!=null&&(Registered||Ready)) {
            message=WindowsWarning;
            if(message!=null)title=extensionWarning!=null?"Windows restricts File Explorer extensions":"Windows is hiding thumbnails";
        }
        if(!busy && !review && UpdateReady&&!Compatibility.WrongArchitecture)button=T("Review update","업데이트 내용 확인","更新内容の確認");
        else if(!busy && !review && Cleanup)button=T("Finish uninstalling","제거 완료","アンインストールの完了");
        bool showAuto=review&&OfferAutomatic;
        Find<StackPanel>("AutoChoice").Visibility=Visible(showAuto);
        automatic.IsEnabled=showAuto;
        Text("AutoLabel").Text=T("Fix previews automatically","미리 보기 자동 복구","プレビューを自動修復する");
        Text("AutoHelp").Text="A helper starts now and at sign-in. It fixes black backgrounds and outdated previews.";
        AutomationProperties.SetName(automatic,Text("AutoLabel").Text);
        AutomationProperties.SetHelpText(automatic,Text("AutoHelp").Text);
        Find<StackPanel>("MissingChoice").Visibility=Visible(showAuto);
        restoreOnMissing.IsEnabled=showAuto;
        Text("MissingLabel").Text=T("Restore previews if this app is missing",
            "앱 이동 또는 삭제 시 기본 미리 보기 복원","アプリの移動・削除時にプレビューを元に戻す");
        Text("MissingHelp").Text=OfferReset?
            "If FolderFrame uninstalls itself, Windows clears all thumbnails for your account.":
            "If FolderFrame uninstalls itself, Windows clears all file and folder thumbnails for your account. Your files won’t change.";
        AutomationProperties.SetName(restoreOnMissing,Text("MissingLabel").Text);
        AutomationProperties.SetHelpText(restoreOnMissing,Text("MissingHelp").Text);
        if(review&&autoOn&&(proposal==Change.Disable||proposal==Change.Uninstall))
            message+="\nAutomatic repair will stop and won’t start the next time you sign in.";
        bool showReset=review&&OfferReset;
        Find<StackPanel>("CacheChoice").Visibility=Visible(showReset);
        rebuild.IsEnabled=showReset;
        Text("RebuildLabel").Text=proposal==Change.Uninstall?
            T("Restore previews in closed folders","열려 있지 않은 폴더의 미리 보기도 복원","現在開いていないフォルダーのプレビューも元に戻す"):
            T("Refresh thumbnails now","지금 미리 보기 새로 고침","今すぐサムネイルを再作成する");
        Text("RebuildHelp").Text="This clears all file and folder thumbnails for your account. Windows rebuilds them as you browse. Your files won’t change."+
            (proposal==Change.Uninstall&&rebuild.IsChecked!=true?
            " If you skip this step, FolderFrame previews may remain after a restart.":"");
        AutomationProperties.SetName(rebuild,Text("RebuildLabel").Text);
        AutomationProperties.SetHelpText(rebuild,Text("RebuildHelp").Text);
        if(showReset&&rebuild.IsChecked==true){
            if(proposal==Change.Enable)button=T("Turn on and refresh","켜고 새로 고침","オンにしてサムネイルを再作成");
            else if(proposal==Change.Update)button=Resume?T("Resume and refresh","업데이트 재개 및 새로 고침","再開してサムネイルを再作成"):T("Update and refresh","업데이트 후 미리 보기 새로 고침","更新してサムネイルを再作成");
            else if(proposal==Change.Disable)button=T("Turn off and refresh","끄고 미리 보기 새로 고침","オフにしてサムネイルを再作成");
            else button=T("Uninstall and refresh","제거 후 미리 보기 새로 고침","アンインストールしてサムネイルを再作成");
        }
        var notice=Find<Border>("Notice");
        notice.Visibility=Visible(title!=null);
        Text("NoticeHeading").Language=localizedTitle?ui.Language:XmlLanguage.GetLanguage("en-US");
        Text("NoticeHeading").Text=title??"";
        Text("Message").Text=message??"";
        AutomationProperties.SetName(notice,Text("NoticeHeading").Text+" "+Text("Message").Text);
        Find<WrapPanel>("Actions").Visibility=Visible(button!=null);
        cancel.Visibility=Visible(review);
        cancel.Content=T("Cancel","취소","キャンセル");
        confirm.Content=button??"";
        confirm.IsEnabled=button!=null;
    }

    void RenderFooter() {
        var footer=Text("Footnote");
        string note=null;
        string save=T("Save "+setupName+" in a folder you plan to keep on this PC.",
            "FolderFrame을 켜기 전에 "+setupName+" 파일을 이 PC에 저장하세요.",
            "FolderFrame をオンにする前に、"+setupName+" をこの PC に保存してください。");
        string keep=T("Keep "+setupName+" in this folder.",setupName+" 파일은 이 폴더에 그대로 두세요.",
            setupName+" はこのフォルダーに残してください。");
        if(demo)note="You’re in demo mode. Your files and Windows settings won’t change.";
        else if(!busy && proposal==Change.None && (Ready||Registered) && !Cleanup && error==null) {
            if(oldFiles)note="FolderFrame is up to date. Windows is still using a file from the previous version. Your settings are saved.";
            else if(updated)note="FolderFrame is up to date. Keep "+setupName+" here. You may still see older previews.";
            else if(uninstalled)note="FolderFrame has been uninstalled. You can delete "+setupName+". Some folders may still show older previews.";
            else if(deferred)note="Your changes are saved. Some open windows may still show older previews.";
            else if(Registered)note=keep;
            else if(removed)note="FolderFrame is off. Windows now manages previews. Your cover choices are saved.";
            else note=save;
        }
        if(!busy&&proposal==Change.None&&!demo&&error==null&&(Registered||Ready)&&!Cleanup){
            if(resetResult==ResetResult.Unavailable)
                note=uninstalled?Messages.RestoreFailed:"Your changes are saved, but Windows couldn’t refresh the thumbnails. Some folders may still show older previews.";
            else if((resetResult==ResetResult.Requested||resetResult==ResetResult.Empty)&&!oldFiles&&!deferred)
                note=Registered?
                    "Keep "+setupName+" here. Windows will recreate thumbnails as you browse.":
                    uninstalled?"FolderFrame has been uninstalled. Windows will recreate thumbnails as you browse.":
                                 "FolderFrame is off. Windows will recreate thumbnails as you browse. Your cover choices are saved.";
        }
        if(!busy&&proposal==Change.None&&!demo&&Registered&&error==null){
            if(autoFailed)note="FolderFrame is on, but automatic repair couldn’t start. Turn FolderFrame off and back on to try again.";
            else if(autoOn&&!autoRunning&&resetResult!=ResetResult.Unavailable&&!oldFiles&&!deferred)
                note="Automatic repair isn’t running. You can start it from the compatibility section above.";
        }
        if(Registered&&WindowsWarning!=null&&!busy&&proposal==Change.None&&error==null&&
           !autoFailed&&!deferred&&!oldFiles&&resetResult!=ResetResult.Unavailable)
            note="FolderFrame is on. Your Windows settings haven’t changed.";
        footer.Language=note==keep||note==save?ui.Language:XmlLanguage.GetLanguage("en-US");
        footer.Text=note??"";
        footer.Visibility=Visible(note!=null);
    }
    [STAThread] static int Main(string[] args) {
        try {
            if(args.Length==1 && args[0]=="--refresh-active")return RefreshWorker.Run(true);
            if(args.Length==1 && args[0]=="--refresh-removed")return RefreshWorker.Run(false);
#if DEBUG
            if(args.Length==1 && args[0]=="--test")return SelfTest.Verify();
            if(args.Length==2 && args[0].StartsWith("--",StringComparison.Ordinal) && Registration.IsLanguage(args[0].Substring(2))) {
                Capture(args[0].Substring(2),"light","off",args[1]);
                return 0;
            }
            if(args.Length==5 && args[0]=="--capture" && Registration.IsLanguage(args[1])) {
                Capture(args[1],args[2],args[3],args[4]);
                return 0;
            }
#endif
            bool demo=args.Length==1 && args[0]=="--demo";
            if(args.Length!=0 && !demo)return 1;
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
            AppContext.SetSwitch("Switch.System.Windows.DoNotUsePresentationDpiCapabilityTier2OrGreater",false);
            var app=new Application();
            var screen=demo?new Setup(null,null,"en",true):new Setup(Registration.Current(),RefreshWorker.TryRefresh);
            screen.PrepareWindow();
            return app.Run(screen.ui);
        } catch(Exception e) {
            if(args.Length==0 || (args.Length==1 && args[0]=="--demo"))Messages.Alert(Messages.Explain(e));
            else Console.Error.WriteLine(Messages.Explain(e));
            return 10;
        }
    }
}
