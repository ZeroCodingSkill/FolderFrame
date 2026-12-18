using System;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

internal sealed partial class Setup {
    bool autoRunning,checking,startingRepair;
    int reportVersion;
    void PrepareCompatibility(){
        Find<Expander>("CompatibilityPanel").Expanded+=(s,e)=>Reveal((Expander)s);
        Find<Button>("CheckNow").Click+=(s,e)=>RunCheck();
        Find<Button>("StartNow").Click+=(s,e)=>RetryRepair();
    }
    void RenderCompatibility(){
        var panel=Find<Expander>("CompatibilityPanel");
        bool show=registration!=null&&!demo&&!busy&&proposal==Change.None;
        panel.Visibility=Visible(show);
        panel.Header=T("Compatibility","호환성","互換性");
        bool canStart=Registered&&autoOn&&!autoRunning;
        panel.Tag=canStart?"Automatic repair isn’t running. You can start it here.":
            T("Check your Windows settings and File Explorer previews",
              "Windows 설정과 폴더 미리 보기 확인","Windows の設定とフォルダーのプレビューを確認します。");
        AutomationProperties.SetName(panel,(string)panel.Header);
        AutomationProperties.SetHelpText(panel,(string)panel.Tag);
        Text("CompatibilityHelp").Text=T(
            "When FolderFrame is on, this check uses the sample files to verify right-click commands and folder previews. Results stay on this PC.",
            "FolderFrame이 켜져 있으면 예제 파일을 사용하여 폴더 표지 메뉴와 미리 보기도 확인합니다. 결과는 이 PC에만 표시됩니다.",
            "FolderFrame がオンの場合は、サンプル ファイルを使って右クリック メニューとフォルダーのプレビューも確認します。結果はこの PC にのみ表示されます。");
        var check=Find<Button>("CheckNow");
        check.Content=T("Check now","지금 확인","今すぐ確認");
        check.IsEnabled=show&&!checking&&!startingRepair;
        var start=Find<Button>("StartNow");
        start.Content=T("Start now","지금 시작","今すぐ開始");
        AutomationProperties.SetHelpText(start,T("Start automatic repair for this session.",
            "시작 앱 설정을 변경하지 않고 자동 복구를 시작합니다.","スタートアップの設定を変更せずに、自動修復を開始します。"));
        AutomationProperties.SetName(Find<TextBox>("CompatibilityReport"),
            T("Compatibility results","호환성 검사 결과","互換性の確認結果"));
        start.Visibility=Visible(canStart);
        start.IsEnabled=show&&canStart&&!startingRepair&&!checking;
        if(!show)ClearReport();
    }
    void Report(string value){
        var output=Find<TextBox>("CompatibilityReport");
        output.Text=value??"";
        output.Visibility=Visible(!String.IsNullOrEmpty(value));
    }
    void ClearReport(){
        reportVersion++;
        Report(null);
    }
    async void RunCheck(){
        if(checking||startingRepair||registration==null||busy||proposal!=Change.None)return;
        Recheck();
        if(unknown)return;
        int version=++reportVersion;
        checking=true;
        RenderCompatibility();
        Report("Checking this PC…");
        try{
            var operation=Compatibility.Check(registration,new WindowInteropHelper(ui).Handle);
            if(await Task.WhenAny(operation,Task.Delay(8000))!=operation&&version==reportVersion)
                Report("File Explorer is taking longer than expected. You can close this window at any time.");
            string result=await operation;
            if(version==reportVersion&&Recheck()&&version==reportVersion)Report(result);
        }catch(Exception e){
            if(version==reportVersion)Report(Messages.Explain(e));
        }finally{
            checking=false;
            RenderCompatibility();
        }
    }
    async void RetryRepair(){
        if(checking||startingRepair||registration==null||busy||proposal!=Change.None)return;
        Recheck();
        if(!Registered||!autoOn||autoRunning)return;
        startingRepair=true;
        Render();
        Report("Starting automatic repair…");
        try{
            bool started=await Task.Run(()=>registration.StartConfigured());
            ReadState();
            if(started&&autoRunning){
                autoFailed=false;
                Report("Automatic repair is running. Your startup settings haven’t changed.");
            }else Report("Automatic repair couldn’t start. In Windows Settings, go to Apps > Startup, then reopen FolderFrame.");
        }catch(Exception e){Failure(e);}
        finally{
            startingRepair=false;
            Render();
        }
    }
}
