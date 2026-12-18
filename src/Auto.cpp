// Optional sign-in companion for the File Explorer thumbnail provider.
// Receives STA events out of process. No directory traversal or periodic scan.
#define FF_AUTO_HOST
#include "Recovery.h"
#include "ShellObserver.h"

namespace {
using namespace ff;
constexpr PCWSTR startupKey=L"Software\\Microsoft\\Windows\\CurrentVersion\\Run";
constexpr PCWSTR startupValue=L"FolderFrame";
#ifdef FF_AUTO_TEST
constexpr PCWSTR single=L"Local\\FolderFrame.TestView." FF_BUILD_VERSION;
constexpr PCWSTR ready=L"Local\\FolderFrame.TestReady." FF_BUILD_VERSION;
#else
constexpr PCWSTR single=L"Local\\FolderFrame.Views." FF_BUILD_VERSION;
constexpr PCWSTR ready=L"Local\\FolderFrame.Ready." FF_BUILD_VERSION;

#endif

struct WatchKey {
    HKEY key=nullptr;
    HANDLE event=nullptr;
    ~WatchKey(){
        if(key)RegCloseKey(key);
        if(event)CloseHandle(event);
    }
    bool arm(){
        return RegNotifyChangeKeyValue(key,FALSE,REG_NOTIFY_CHANGE_LAST_SET,event,TRUE)==ERROR_SUCCESS;
    }
    bool open(PCWSTR name){
        return !RegOpenKeyExW(HKEY_CURRENT_USER,name,0,KEY_NOTIFY,&key)&&
               (event=CreateEventW(nullptr,FALSE,FALSE,nullptr))&&arm();
    }
};

struct SignIn {
    WatchKey binding,owner,run;
    HANDLE files=INVALID_HANDLE_VALUE;
    wchar_t app[MAX_PATH]{},own[MAX_PATH]{};
    ~SignIn(){if(files!=INVALID_HANDLE_VALUE)FindCloseChangeNotification(files);}
    __declspec(noinline) bool selected()const{
        wchar_t value[MAX_PATH+24]{},expected[MAX_PATH+24]{};
        DWORD bytes=sizeof(value);
        return SUCCEEDED(StringCchPrintfW(expected,ARRAYSIZE(expected),L"\"%ls\" --watch",own))&&
               !RegGetValueW(HKEY_CURRENT_USER,startupKey,startupValue,RRF_RT_REG_SZ,
                             nullptr,value,&bytes)&&bytes==(lstrlenW(value)+1)*sizeof(wchar_t)&&
               Equal(value,expected);
    }
    bool start(){
        wchar_t bin[MAX_PATH]{},folder[MAX_PATH]{};
        DWORD size=sizeof(app);
        if(!removal::directory(nullptr,bin)||!Join(own,bin,L"FolderFrame-Refresh.exe")||
           !binding.open(bindingKey)||!owner.open(directoryKey)||
           !run.open(startupKey)||!selected()||
           RegGetValueW(HKEY_CURRENT_USER,directoryKey,L"SettingsApp",RRF_RT_REG_SZ,nullptr,app,&size)||
           size<16||size!=(lstrlenW(app)+1)*sizeof(wchar_t)||app[1]!=L':'||app[2]!=L'\\'||
           VolumeKind(app)!=DRIVE_FIXED||FAILED(StringCchCopyW(folder,MAX_PATH,app)))return false;
        auto last=wcsrchr(folder,L'\\');
        if(!last)return false;
        if(last==folder+2)++last;
        *last=0;
        // Observe only directory-entry changes beside the settings EXE.
        // No file names are returned and no subdirectories are watched.
        files=FindFirstChangeNotificationW(folder,FALSE,FILE_NOTIFY_CHANGE_FILE_NAME);
        return true;
    }
    bool missing()const{
        if(GetFileAttributesW(app)!=INVALID_FILE_ATTRIBUTES)return false;
        auto code=GetLastError();
        return code==ERROR_FILE_NOT_FOUND||code==ERROR_PATH_NOT_FOUND;
    }
    // A file manager may rename the EXE twice when replacing it. Recheck
    // after a short grace period and let the existing verified uninstaller
    // independently confirm the binding, original path and missing file.
    void recover(){
        if(!missing()||!selected()||ProviderEnabled())return;
        HANDLE child=removal::launch(nullptr);
#ifdef FF_AUTO_TEST
        FixtureChild(child);
#endif
        if(child)CloseHandle(child);
    }
};
struct EventHost {
    ShellObserver observer;
    HWND host=nullptr;
    UINT taskbar=0;
    bool settingsPending=false,displayPending=false,wasAllowed=false,showedDesktop=false;
    static LRESULT CALLBACK onMessage(HWND h,UINT message,WPARAM a,LPARAM b){
        auto self=reinterpret_cast<EventHost*>(GetWindowLongPtrW(h,GWLP_USERDATA));
        if(self&&message==self->taskbar&&message){self->observer.reset=true;return 0;}
        // The callback can reenter during a shell call. Only record flags.
        // Do not read message pointers, inspect windows or decode here.
        if(self){
            if(message==WM_DISPLAYCHANGE||message==WM_DPICHANGED)self->displayPending=true;
            if(message==WM_SETTINGCHANGE){
                self->settingsPending=true;
                if(a==SPI_SETWORKAREA||a==SPI_SETICONMETRICS)self->displayPending=true;
            }
        }
        if(message==WM_CLOSE||(message==WM_ENDSESSION&&a)){PostQuitMessage(0);return 0;}
        return DefWindowProcW(h,message,a,b);
    }
    void reconsiderViews(){
        if(!settingsPending&&!displayPending)return;
        const bool changed=displayPending;
        settingsPending=displayPending=false;
        const bool allowed=PreviewAllowed();
        const bool shown=ShellObserver::desktopIconsShown();
        // Reuse the existing coalesced passes after a display change or
        // when thumbnail display resumes. Ignore unrelated preferences.
        if(allowed&&(changed||!wasAllowed||(shown&&!showedDesktop))){
            observer.desktop=shown;
            observer.schedule.wake(true);
        }
        wasAllowed=allowed;
        showedDesktop=shown;
    }
    bool open(){
        WNDCLASSW wc{};
        wc.hInstance=GetModuleHandleW(nullptr);
        wc.lpfnWndProc=onMessage;
        wc.lpszClassName=L"FolderFrame.Views." FF_BUILD_VERSION;
        if(!RegisterClassW(&wc))return false;
        taskbar=RegisterWindowMessageW(L"TaskbarCreated");
        // A hidden top-level window receives Explorer's restart broadcast.
        host=CreateWindowExW(WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE,wc.lpszClassName,L"",
                             WS_POPUP,0,0,0,0,nullptr,nullptr,wc.hInstance,nullptr);
        if(!host)return false;
        SetWindowLongPtrW(host,GWLP_USERDATA,reinterpret_cast<LONG_PTR>(this));
        return true;
    }
    ~EventHost(){if(host)DestroyWindow(host);}
    int loop(SignIn& sign){
        HANDLE waits[]={sign.binding.event,sign.owner.event,sign.run.event,sign.files};
        DWORD count=sign.files==INVALID_HANDLE_VALUE?3:4;
        if(!open())return 4;
#ifdef FF_AUTO_TEST
        observer.diagnostic=true;
#endif
        wasAllowed=PreviewAllowed();
        showedDesktop=ShellObserver::desktopIconsShown();
        observer.connect();
        HANDLE signal=CreateEventW(nullptr,TRUE,FALSE,ready);
        if(signal)SetEvent(signal);
        int status=0;
        ULONGLONG deadline=0;
        bool recheck=true;
        for(;;){
            auto now=GetTickCount64();
            if(recheck||(deadline&&now>=deadline)){
                recheck=false;
                if(!sign.selected())break;
                if(ProviderEnabled())deadline=0;
                else if(!sign.missing())break;
                else if(!deadline)deadline=now+1700;
                else if(now>=deadline){status=7;break;}
            }
            // Keep pumping STA messages while a replacement is pending.
            // Do not process thumbnails until the original path is back.
            if(!deadline){
                reconsiderViews();
                observer.step();
            }
            DWORD delay=deadline?DWORD(deadline-now):observer.delay();
            auto result=MsgWaitForMultipleObjectsEx(count,waits,delay,QS_ALLINPUT,MWMO_INPUTAVAILABLE);
            if(result==WAIT_FAILED){status=5;break;}
            if(result==WAIT_TIMEOUT)continue;
            if(result==WAIT_OBJECT_0+count){
                MSG msg{};
                bool done=false;
                for(unsigned i=0;i<64&&PeekMessageW(&msg,nullptr,0,0,PM_REMOVE);++i){
                    if(msg.message==WM_QUIT){done=true;break;}
                    TranslateMessage(&msg);
                    DispatchMessageW(&msg);
                }
                if(done)break;
                continue;
            }
            if(result==WAIT_OBJECT_0&&!sign.binding.arm())break;
            if(result==WAIT_OBJECT_0+1&&!sign.owner.arm())break;
            if(result==WAIT_OBJECT_0+2&&!sign.run.arm())break;
            if(result==WAIT_OBJECT_0+3&&!FindNextChangeNotification(sign.files))count=3;
            recheck=true;
        }
        if(signal){ResetEvent(signal);CloseHandle(signal);}
        return status;
    }
};
static int run(){
    SignIn sign;
    if(!sign.start())return 2;
    int status=EventHost().loop(sign);
    // The observer and its COM connections are gone before uninstall starts.
    if(status==7){sign.recover();return 0;}
    return status;
}
static int entry(int argc,wchar_t** argv){
    if(argc!=2||wcscmp(argv[1],L"--watch")||!SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32))return 1;
    HANDLE guard=CreateMutexW(nullptr,TRUE,single);
    if(!guard)return 3;
    if(GetLastError()==ERROR_ALREADY_EXISTS){CloseHandle(guard);return 0;}
    int status=6;
    if(SUCCEEDED(OleInitialize(nullptr))){
        SetPriorityClass(GetCurrentProcess(),BELOW_NORMAL_PRIORITY_CLASS);
        status=run();
        OleUninitialize();
    }
    ReleaseMutex(guard);
    CloseHandle(guard);
    return status;
}
}
#ifndef FF_AUTO_TEST
#ifdef FF_FREESTANDING
int wmain(int argc,wchar_t** argv){return entry(argc,argv);}
#else
int WINAPI wWinMain(HINSTANCE,HINSTANCE,PWSTR,int){
    int n=0;
    auto args=CommandLineToArgvW(GetCommandLineW(),&n);
    if(!args)return 1;
    int result=entry(n,args);
    LocalFree(args);
    return result;
}
#endif
#endif
