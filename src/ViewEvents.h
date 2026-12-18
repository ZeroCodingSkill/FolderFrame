#pragma once
#include "ComServer.h"
#include "Visible.h"
#include <ocidl.h>
#include <exdispid.h>

namespace ff {
// Advise may reenter during a shell call. A callback only records a deadline
// on this STA. No Windows object, folder name or navigation URL is retained.
struct ViewSchedule {
    ULONGLONG due=0,settle=0,first=0;
    unsigned signals=0;
    bool topology=false;
    HWND target=nullptr,settledTarget=nullptr;
    void wake(bool changed=false,HWND root=nullptr){
        auto now=GetTickCount64();
        // A scroll normally concerns one frame. Ambiguous events or bursts
        // across different frames must still cover all windows on settling.
        if(!due)target=root;
        else if(root!=target)target=nullptr;
        if(!settle)settledTarget=root;
        else if(root!=settledTarget)settledTarget=nullptr;
        topology|=changed;
        if(!first)first=now;
        ++signals;
        due=now+120;
        if(due>first+450)due=first+450;
        settle=now+1150;
    }
    bool ready(bool& rebuild,HWND& frame){
        auto now=GetTickCount64();
        if(due&&now>=due){
            due=first=0;
            frame=target;
            rebuild=topology;
            topology=false;
            return true;
        }
        if(!due&&settle&&now>=settle){
            settle=0;
            frame=settledTarget;
            rebuild=true;
            return true;
        }
        return false;
    }
    DWORD delay()const{
        auto next=due?due:settle;
        if(!next)return INFINITE;
        auto now=GetTickCount64();
        return now>=next?0:DWORD(next-now);
    }
};

class ExplorerSignal final:public IDispatch,public Counted<ExplorerSignal> {
public:
    ViewSchedule* schedule=nullptr;
    REF_METHODS
    HR QueryInterface(REFIID iid,void** out) override{
        if(!out)return E_POINTER;
        *out=nullptr;
        if(iid==IID_IUnknown||iid==IID_IDispatch||iid==DIID_DShellWindowsEvents||
           iid==DIID_DWebBrowserEvents2)*out=static_cast<IDispatch*>(this);
        QI_END
    }
    HR GetTypeInfoCount(UINT* n) override{if(!n)return E_POINTER;*n=0;return S_OK;}
    HR GetTypeInfo(UINT,LCID,ITypeInfo**) override{return E_NOTIMPL;}
    HR GetIDsOfNames(REFIID,LPOLESTR*,UINT,LCID,DISPID*) override{return E_NOTIMPL;}
    HR Invoke(DISPID id,REFIID,LCID,WORD,DISPPARAMS*,VARIANT*,EXCEPINFO*,UINT*) override{
        if(!schedule)return S_OK;
        switch(id){
        case DISPID_WINDOWREGISTERED:case DISPID_WINDOWREVOKED:case DISPID_ONQUIT:
            schedule->wake(true);break;
        case DISPID_NAVIGATECOMPLETE2:case DISPID_DOCUMENTCOMPLETE:case DISPID_WINDOWSTATECHANGED:
            schedule->wake();break;
        }
        return S_OK;
    }
};
struct ViewConnection {
    Ref<IConnectionPoint> events;
    DWORD cookie=0;
    bool link(IUnknown* source,REFIID iid,ExplorerSignal* target){
        Ref<IConnectionPointContainer> parent;
        return source&&target&&!events.p&&SUCCEEDED(source->QueryInterface(IID_PPV_ARGS(&parent.p)))&&
            parent.p&&SUCCEEDED(parent->FindConnectionPoint(iid,&events.p))&&events.p&&
            SUCCEEDED(events->Advise(target,&cookie))&&cookie;
    }
    void reset(){
        if(!events.p)return;
        if(cookie)events->Unadvise(cookie);
        cookie=0;
        events.p->Release();
        events.p=nullptr;
    }
    ~ViewConnection(){reset();}
};
}
