using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Runtime.InteropServices;

internal sealed partial class Setup {
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);

    void ApplyTheme(bool dark,bool contrast) {
        void Brush(string key,string light,string night,Color system) {
            var value=contrast?system:(Color)ColorConverter.ConvertFromString(dark?night:light);
            var brush=new SolidColorBrush(value);
            brush.Freeze();
            ui.Resources[key]=brush;
        }
        Brush("Canvas","#F3F3F3","#202020",SystemColors.WindowColor);
        Brush("Ink","#191919","#F6F6F6",SystemColors.WindowTextColor);
        Brush("Secondary","#5D5D5D","#C0C0C0",SystemColors.WindowTextColor);
        Brush("Line","#DFDFDF","#3C3C3C",SystemColors.WindowTextColor);
        Brush("PanelFill","#FBFBFB","#2B2B2B",SystemColors.WindowColor);
        Brush("Paper","#FFFFFF","#191919",SystemColors.WindowColor);
        Brush("ControlEdge","#D5D5D5","#535353",SystemColors.WindowTextColor);
        Brush("ControlFill","#F4F4F4","#343434",SystemColors.WindowColor);
        Brush("Accent","#0067B7","#91C8FC",SystemColors.HighlightColor);
        Brush("OnAccent","#FFFFFF","#131820",SystemColors.HighlightTextColor);
        Brush("Hover","#F1F1F1","#363636",SystemColors.WindowColor);
        Brush("SelectedFill","#E6F2FC","#29425C",SystemColors.HighlightColor);
        Brush("SelectedInk","#191919","#F6F6F6",SystemColors.HighlightTextColor);
    }

    void FollowWindows() {
        bool dark=false,contrast=SystemParameters.HighContrast;
        try {
            using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                dark=object.Equals(key?.GetValue("AppsUseLightTheme"),0);
        } catch(System.Security.SecurityException){} catch(UnauthorizedAccessException){} catch(IOException){}
        ApplyTheme(dark,contrast);
        var handle=new WindowInteropHelper(ui).Handle;
        if(handle==IntPtr.Zero)return;
        int title=dark&&!contrast?1:0;
        // DWMWA_USE_IMMERSIVE_DARK_MODE only affects this window's own frame.
        try { DwmSetWindowAttribute(handle,20,ref title,sizeof(int)); }
        catch(DllNotFoundException){} catch(EntryPointNotFoundException){}
    }

    void PreferenceChanged(object sender,UserPreferenceChangedEventArgs e) {
        if(!ui.Dispatcher.HasShutdownStarted)
            ui.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
                if(ui.IsLoaded){FollowWindows();QueueFit();}
            }));
    }

    bool moving,fitQueued;
    IntPtr DisplayMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l,ref bool handled) {
        // Keep WPF in charge of WM_DPICHANGED and its suggested rectangle.
        switch(msg){
            case 0x0231: moving=true;break; // enter size/move
            case 0x0232: moving=false;QueueFit();break;
            case 0x02e0: case 0x007e: case 0x001a: QueueFit();break;
        }
        return IntPtr.Zero;
    }
    void QueueFit(){
        if(fitQueued||moving||ui.Dispatcher.HasShutdownStarted)return;
        fitQueued=true;
        ui.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            fitQueued=false;
            if(ui.IsLoaded&&!moving)FitMonitor();
        }));
    }
    void FitMonitor(){
        var scroll=Find<ScrollViewer>("Viewport");
        FitViewport(scroll);
        if(ui.WindowState!=WindowState.Normal){
            scroll.MaxHeight=double.PositiveInfinity;
            return;
        }
        var hwnd=new WindowInteropHelper(ui).Handle;
        var display=DisplayArea.Read(hwnd);
        var width=display?.AvailableWidth??Math.Max(1,SystemParameters.WorkArea.Width-16);
        var height=display?.AvailableHeight??Math.Max(1,SystemParameters.WorkArea.Height-16);
        ui.MinWidth=Math.Min(340,width);
        ui.MinHeight=Math.Min(220,height);
        if(ui.Width>width)ui.Width=width;
        if(ui.SizeToContent==SizeToContent.Height){
            scroll.MaxHeight=Math.Max(1,height-(display?.FrameHeight??44));
        }else{
            scroll.MaxHeight=double.PositiveInfinity;
            if(ui.Height>height)ui.Height=height;
        }
        if(ui.IsLoaded&&!moving)display?.KeepInWorkArea(hwnd);
    }
    void PrepareWindow() {
        var scroll=Find<ScrollViewer>("Viewport");
        HwndSource source=null;
        ui.SourceInitialized+=(s,e)=>{
            source=HwndSource.FromHwnd(new WindowInteropHelper(ui).Handle);
            source?.AddHook(DisplayMessage);
            FitMonitor();
            FollowWindows();
            SystemEvents.UserPreferenceChanged+=PreferenceChanged;
        };
        ui.Closed+=(s,e)=>{
            SystemEvents.UserPreferenceChanged-=PreferenceChanged;
            if(source!=null&&!source.IsDisposed)source.RemoveHook(DisplayMessage);
        };
        ui.Loaded+=(s,e)=>QueueFit();
        ui.StateChanged+=(s,e)=>QueueFit();
        ui.SizeChanged+=(s,e)=>QueueFit();
        scroll.SizeChanged+=(s,e)=>FitViewport(scroll);
    }
    void FitViewport(ScrollViewer scroll) {
        // Choose one layout for this width whether or not a scrollbar is
        // showing. A shorter layout can itself make the scrollbar vanish.
        // Reserve the current Windows metric in WPF units to avoid a loop.
        var width=scroll.ActualWidth;
        if(width<=0)return;
        var gutter=Math.Ceiling(SystemParameters.VerticalScrollBarWidth);
        FitWidth(Math.Max(1,width-gutter));
    }
    void FitWidth(double width) {
        if(width<=0)return;
        var compact=width<515;
        var narrow=width<404;
        Find<StackPanel>("Body").Margin=narrow?new Thickness(9,11,9,14):
            compact?new Thickness(14,15,14,16):new Thickness(28,18,28,22);
        picker.Width=narrow?102:compact?112:137;
        before.MaxHeight=after.MaxHeight=narrow?112:compact?138:174;
        Find<StackPanel>("ExamplePath").Visibility=Visible(!narrow);
        Find<Grid>("Comparison").ColumnDefinitions[1].Width=new GridLength(narrow?34:48);
        Text("SwitchState").Visibility=Visible(!narrow);
        Find<Border>("Notice").Padding=narrow?new Thickness(10):new Thickness(16,13,16,13);
        Find<System.Windows.Shapes.Path>("NoticeIcon").Visibility=Visible(!narrow);
    }
    void Reveal(FrameworkElement target) {
        if(!ui.IsLoaded)return;
        ui.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            if(target.IsVisible)target.BringIntoView();
        }));
    }
#if DEBUG
    StackPanel Layout(double width) {
        FitWidth(width);
        var page=Find<StackPanel>("Page");
        page.Measure(new Size(width,double.PositiveInfinity));
        page.Arrange(new Rect(new Size(width,page.DesiredSize.Height)));
        page.UpdateLayout();
        return page;
    }
    static void Capture(string languageCode,string theme,string mode,string target) {
        var view=new Setup(null,null,languageCode,mode=="demo");
        if(theme!="light" && theme!="dark" && theme!="contrast")throw new ArgumentException("Invalid theme.");
        view.ApplyTheme(theme=="dark",theme=="contrast");
        switch(mode) {
            case "off": case "demo": break;
            case "update": view.state=InstallState.UpdateOn;view.fromVersion=Registration.LatestPrior;break;
            case "update-off": view.state=InstallState.UpdateOff;view.fromVersion=Registration.LatestPrior;break;
            case "update-review": view.state=InstallState.UpdateOn;view.fromVersion=Registration.LatestPrior;view.proposal=Change.Update;break;
            case "resume": view.state=InstallState.ResumeOn;view.fromVersion=Registration.LatestPrior;break;
            case "on": view.state=InstallState.Registered;view.removable=view.uninstallable=true;break;
            case "review": view.proposal=Change.Enable;break;
            case "remove": view.state=InstallState.Registered;view.removable=view.uninstallable=true;view.proposal=Change.Disable;break;
            case "uninstall": view.state=InstallState.Registered;view.removable=view.uninstallable=true;view.proposal=Change.Uninstall;break;
            case "details": view.Find<Expander>("Details").IsExpanded=true;break;
            case "repair": view.state=InstallState.Repair;view.removable=true;break;
            case "conflict": view.state=InstallState.Conflict;break;
            case "cleanup": view.pendingFile=view.removable=true;break;
            case "narrow": view.proposal=Change.Enable;view.Find<Expander>("Details").IsExpanded=true;break;
            default: throw new ArgumentException("Invalid capture mode.");
        }
        view.automatic.IsChecked=view.OfferAutomatic;
        view.restoreOnMissing.IsChecked=view.OfferAutomatic;
        view.rebuild.IsChecked=view.OfferReset&&(view.proposal==Change.Enable||view.proposal==Change.Update||view.proposal==Change.Uninstall);
        view.Render();
        var page=view.Layout(mode=="narrow"?380:652);
        var img=new RenderTargetBitmap((int)Math.Ceiling(page.ActualWidth*2),(int)Math.Ceiling(page.ActualHeight*2),192,192,PixelFormats.Pbgra32);
        img.Render(page);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(img));
        using(var file=File.Create(target))encoder.Save(file);
    }
#endif
}
