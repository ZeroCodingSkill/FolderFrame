#pragma once
#include "ViewEvents.h"
#include "Viewport.h"

namespace ff {
// Receive only shell events from the Explorer processes owning these views.
// No injected DLL, input monitoring, polling or window title inspection.
struct ViewChanges {
    static inline ViewSchedule* schedule=nullptr;
    DWORD pid=0;
    HWINEVENTHOOK scroll=nullptr,reorder=nullptr,show=nullptr,size=nullptr,focus=nullptr,name=nullptr;
    static bool shellFrame(HWND w){
        wchar_t cls[40]{};
        if(!w||!GetClassNameW(w,cls,ARRAYSIZE(cls)))return false;
        return Equal(cls,L"CabinetWClass")||Equal(cls,L"ExploreWClass");
    }
    static void CALLBACK signal(HWINEVENTHOOK,DWORD what,HWND window,LONG object,LONG child,DWORD,DWORD){
        if(!schedule||!window||child!=CHILDID_SELF)return;
        if(what==EVENT_OBJECT_NAMECHANGE&&object!=OBJID_WINDOW)return;
        if(what==EVENT_OBJECT_REORDER){
            wchar_t cls[40]{};
            if(!GetClassNameW(window,cls,ARRAYSIZE(cls))||!Equal(cls,L"DirectUIHWND"))return;
        }
        if(what==EVENT_OBJECT_SHOW){
            wchar_t cls[40]{};
            if(object!=OBJID_WINDOW||!GetClassNameW(window,cls,ARRAYSIZE(cls))||
               !Equal(cls,L"SHELLDLL_DefView"))return;
        }
        HWND root=GetAncestor(window,GA_ROOT);
        if(!shellFrame(root)||(what==EVENT_OBJECT_NAMECHANGE&&root!=window))return;
        schedule->wake(false,root);
    }
    HWINEVENTHOOK watch(DWORD event)const{
        return pid?SetWinEventHook(event,event,nullptr,signal,pid,0,
                                          WINEVENT_OUTOFCONTEXT|WINEVENT_SKIPOWNPROCESS):nullptr;
    }
    void attach(DWORD owner){
        pid=owner;
        reorder=watch(EVENT_OBJECT_REORDER);
        scroll=watch(EVENT_OBJECT_CONTENTSCROLLED);
        show=watch(EVENT_OBJECT_SHOW);
        size=watch(EVENT_SYSTEM_MOVESIZEEND);
        focus=watch(EVENT_SYSTEM_FOREGROUND);
        name=watch(EVENT_OBJECT_NAMECHANGE);
    }
    ~ViewChanges(){
        if(reorder)UnhookWinEvent(reorder);
        if(scroll)UnhookWinEvent(scroll);
        if(show)UnhookWinEvent(show);
        if(size)UnhookWinEvent(size);
        if(focus)UnhookWinEvent(focus);
        if(name)UnhookWinEvent(name);
    }
};

struct ShellObserver {
    // Folder views can expose offscreen rows when UI Automation is missing.
    // The desktop has no scrolling list. Its visible set can span monitors.
    static constexpr unsigned folderFallback=128,desktopLimit=4096;
    static bool desktopIconsShown(){
        SHELLFLAGSTATE flags{};
        SHGetSettings(&flags,SSF_HIDEICONS);
        return !flags.fHideIcons;
    }
    struct Session {
        Session* next=nullptr;
        ViewConnection navigation;
        ViewChanges changes;
        Ref<IUnknown> id;
        DWORD process=0;
        HWND frame=nullptr;
        bool seen=false;
    };
    ViewSchedule schedule;
    Ref<ExplorerSignal> sink;
    Ref<IShellWindows> windows;
    ViewConnection list;
    Session* sessions=nullptr;
    Ref<IFolderView2> current;
    RepairPage page;
    Viewport viewport;
    LONG next=0,count=0;
    unsigned viewLimit=folderFallback;
    HWND target=nullptr;
    bool diagnostic=false,preview=false;
    bool topology=false,busy=false,desktop=false,reset=false;
    bool desktopView=false,revisitDesktop=false;
    ULONGLONG retry=0;
    unsigned activeSignals=0;
    unsigned connects=0,observed=0,checked=0,repaired=0,failures=0;
    template<class T> static void release(Ref<T>& value){
        T* saved=value.p;value.p=nullptr;
        if(saved)saved->Release();
    }
    void prune(bool all){
        auto link=&sessions;
        while(*link){
            Session* node=*link;
            if(!all&&node->seen){link=&node->next;continue;}
            *link=node->next;
            node->~Session();
            HeapFree(GetProcessHeap(),0,node);
        }
    }
    void detach(){
        release(current);
        viewport.clear();
        prune(true);
        list.reset();
        release(windows);
        busy=false;
    }
    ~ShellObserver(){
        ViewChanges::schedule=nullptr;
        if(sink.p)sink->schedule=nullptr;
        detach();
    }
    bool connect(){
        detach();
        reset=false;
        if(!sink.p)sink.p=ExplorerSignal::make();
        if(!sink.p)return false;
        sink->schedule=&schedule;
        ViewChanges::schedule=&schedule;
        if(FAILED(CoCreateInstance(CLSID_ShellWindows,nullptr,CLSCTX_LOCAL_SERVER,
                                   IID_PPV_ARGS(&windows.p)))||!windows.p||
           !list.link(windows.p,DIID_DShellWindowsEvents,sink.p)){
            detach();
            retry=GetTickCount64()+5000;
            return false;
        }
        ++connects;
        desktop=true;
        retry=0;
        schedule.wake(true);
        return true;
    }
    void listen(IDispatch* dispatch,HWND window){
        Ref<IUnknown> id;
        if(FAILED(dispatch->QueryInterface(IID_PPV_ARGS(&id.p)))||!id.p)return;
        DWORD pid=0;
        if(!GetWindowThreadProcessId(window,&pid)||!pid)return;
        for(Session* p=sessions;p;p=p->next){
            if(p->id.p==id.p){
                p->seen=true;
                p->process=pid;
                p->frame=window;
                if(!p->navigation.cookie){
                    p->navigation.reset();
                    p->navigation.link(dispatch,DIID_DWebBrowserEvents2,sink.p);
                }
                return;
            }
        }
        auto memory=HeapAlloc(GetProcessHeap(),HEAP_ZERO_MEMORY,sizeof(Session));
        if(!memory)return;
        auto p=new(memory) Session();
        p->id.p=id.p;id.p=nullptr;
        p->seen=true;
        p->navigation.link(dispatch,DIID_DWebBrowserEvents2,sink.p);
        p->process=pid;
        p->frame=window;
        p->next=sessions;
        sessions=p;
    }
    void finishTopology(){
        prune(false);
        // One set of event subscriptions per Explorer process. Waiting
        // until pruning also handles closing the tab that owned this set.
        for(auto p=sessions;p;p=p->next){
            bool attached=false;
            for(auto q=sessions;q;q=q->next){
                if(q->changes.pid==p->process){attached=true;break;}
            }
            if(!attached)p->changes.attach(p->process);
        }
    }
    // On a single-tab scroll use the existing event subscription's identity.
    // The browser, active view, visibility and frame are checked afresh.
    // Multiple tabs or a stale session fall back to the regular enumeration.
    bool openTarget(){
        Session* found=nullptr;
        for(auto p=sessions;p;p=p->next)if(p->frame==target){
            if(found)return false;
            found=p;
        }
        return found&&open(0,found->id.p);
    }
    void begin(bool rebuild){
        release(current);
        busy=false;
        next=count=0;
        topology=rebuild;
        if(revisitDesktop){desktop=true;revisitDesktop=false;}
        if(!topology&&target&&openTarget()){
            busy=true;
            return;
        }
        if(!windows.p||FAILED(windows->get_Count(&count))){
            reset=true;
            return;
        }
        if(topology)for(auto p=sessions;p;p=p->next)p->seen=false;
        busy=true;
    }
    bool open(LONG index,IUnknown* known=nullptr){
        Ref<IDispatch> disp;
        VARIANT v{};
        v.vt=VT_I4;
        if(known){
            if(FAILED(known->QueryInterface(IID_PPV_ARGS(&disp.p))))return false;
        }else if(index<0){
            if(!desktopIconsShown())return false;
            VARIANT empty{};
            v.lVal=CSIDL_DESKTOP;
            LONG hwnd=0;
            if(windows->FindWindowSW(&v,&empty,SWC_DESKTOP,&hwnd,SWFO_NEEDDISPATCH,&disp.p)!=S_OK)return false;
        }else{
            v.lVal=index;
            if(windows->Item(v,&disp.p)!=S_OK)return false;
        }
        Ref<IServiceProvider> services;
        Ref<IShellBrowser> browser;
        Ref<IShellView> view;
        HWND window=nullptr;
        if(!disp.p||FAILED(disp->QueryInterface(IID_PPV_ARGS(&services.p)))||!services.p||
           FAILED(services->QueryService(SID_STopLevelBrowser,IID_PPV_ARGS(&browser.p)))||!browser.p||
           FAILED(browser->GetWindow(&window))||!window)return false;
        HWND root=GetAncestor(window,GA_ROOT);
        if(index>=0){
            if(!ViewChanges::shellFrame(root))return false;
            if(topology)listen(disp.p,root);
            // Keep subscriptions for other tabs and windows current without
            // enumerating their rows or opening their cached thumbnails.
            if(target&&target!=root)return false;
        }
        if(!IsWindowVisible(window)||IsIconic(root)||
           FAILED(browser->QueryActiveShellView(&view.p))||!view.p||
           FAILED(view->GetWindow(&window))||!IsWindowVisible(window)||
           FAILED(view->QueryInterface(IID_PPV_ARGS(&current.p)))||!current.p)return false;
        activeSignals=schedule.signals;
        page=RepairPage{};
        viewport.clear();
        // The desktop has no scrollable list. On folder windows use the
        // ItemsView snapshot, falling back to a bounded shell enumeration
        // when accessibility metadata is missing or the view is changing.
        int total=0;
        desktopView=index<0;
        viewLimit=folderFallback;
        preview=PreviewView(current.p);
        if(!diagnostic&&preview&&current->ItemCount(SVGIO_ALLVIEW,&total)==S_OK&&total>0){
            if(desktopView)viewLimit=UINT(total)<desktopLimit?UINT(total):desktopLimit;
            else viewport.read(window,total);
        }
        ++observed;
        return true;
    }
    // Yield between batches, never wait for media in an event handler.
    // Every visible item can be reached, even on a wide or high-DPI view.
    void step(){
        if(reset||(retry&&GetTickCount64()>=retry)){connect();return;}
        if(!windows.p)return;
        bool rebuild=false;
        if(!busy&&schedule.ready(rebuild,target))begin(rebuild);
        if(!busy)return;
        if(!current.p){
            if(next<count){
                if(!open(next++))return;
            }else if(desktop){
                desktop=false;
                if(!open(-1))return;
            }else{
                if(topology)finishTopology();
                busy=false;
                return;
            }
        }
        if(diagnostic){
            if(preview){
                int first=-1;
                if(current->GetVisibleItem(-1,FALSE,&first)==S_OK)++checked;
            }
        }else if(preview){
            if(activeSignals==schedule.signals){
                if(page.more(current.p,viewport.indexes,viewport.length,viewLimit))return;
            }else{
                if(desktopView)revisitDesktop=true;
                // Another frame interrupted this pass after a batch. Include
                // the unfinished frame even if its own settle timer just fired.
                if(schedule.settledTarget!=target)schedule.settledTarget=nullptr;
            }
        }
        checked+=page.eligible;
        repaired+=page.repaired;
        failures+=page.errors;
        viewport.clear();
        release(current);
    }
    DWORD delay()const{
        if(reset)return 0;
        if(retry){
            auto now=GetTickCount64();
            return now>=retry?0:DWORD(retry-now);
        }
        if(busy)return 12;
        return schedule.delay();
    }
};
}
