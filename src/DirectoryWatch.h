#pragma once
#include "FolderEvents.h"
#include "Refresh.h"
#include "ComServer.h"

namespace ff {
// Requests for albums under a common parent share an asynchronous directory
// read. A fixed set of active parents and a bounded queue trade coverage for a
// predictable footprint. No permanent thread, hook or startup application.
template<unsigned Limit=24,DWORD IntervalMs=850,DWORD LifetimeMs=120000>
class DirectoryWatch {
    static_assert(Limit>0&&Limit<=MAXIMUM_WAIT_OBJECTS);
    struct Slot {
        FolderEvents* source;
        ULONGLONG last,order;
        bool overflow;
    };
    struct Job {
        wchar_t path[MAX_PATH];
        bool directory;
    };
    SRWLOCK lock=SRWLOCK_INIT;
    Slot slots[Limit]{};
    FolderEvents* reading=nullptr;
    PTP_TIMER timer=nullptr;
    HMODULE library=nullptr;
    ULONGLONG serial=0;
    // Only the one-shot timer owns the queue. No shell calls under the lock.
    Job jobs[96]{};
    unsigned count=0;
    // Paths never leave memory. Only this small recent set is eligible for
    // best-effort restoration while the host is still running at removal.
    wchar_t recent[96][MAX_PATH]{};
    unsigned next=0;
    bool restoring=false;
    unsigned removalWait=0;

    // The timer already watching these folders can check a large render
    // after the caller has returned it to the cache. A bounded queue holds
    // paths only, never bitmaps. No synchronous call back into the provider.
    struct Pending {
        Pending* next;
        ULONGLONG due;
        UINT resume;
        bool selection;
        wchar_t path[MAX_PATH];
    };
    Pending* head=nullptr;
    Pending* tail=nullptr;
    // A shared bound covers both the initial checks and deferred large
    // entries. The same timer services both lists. No extra worker thread.
    Pending* refill=nullptr;
    Pending* active=nullptr;
    unsigned pending=0;

    void enqueueCheck(PCWSTR path,bool selection){
        if(active&&Equal(active->path,path))return;
        for(auto p=head;p;p=p->next)if(Equal(p->path,path)){
            if(!selection)p->selection=false;
            return;
        }
        // A new large render supersedes a queued refill for the same folder.
        auto link=&refill;
        while(*link&&!Equal((*link)->path,path))link=&(*link)->next;
        auto p=*link;
        if(p){
            if(selection)return;
            *link=p->next;
            p->next=nullptr;
            p->resume=0;
            --pending;
        }else{
            if(pending>=256)return;
            p=static_cast<Pending*>(HeapAlloc(GetProcessHeap(),HEAP_ZERO_MEMORY,sizeof(Pending)));
            if(!p)return;
            StringCchCopyW(p->path,MAX_PATH,path);
        }
        p->selection=selection;
        p->due=GetTickCount64()+180;
        if(tail)tail->next=p;
        else head=p;
        tail=p;
        ++pending;
    }
    void dropLarge(){
        while(head){
            auto p=head;
            head=p->next;
            HeapFree(GetProcessHeap(),0,p);
        }
        tail=nullptr;
        while(refill){
            auto p=refill;
            refill=p->next;
            HeapFree(GetProcessHeap(),0,p);
        }
        pending=0;
    }
    static bool autoRepairOn(){
        HANDLE ready=OpenEventW(SYNCHRONIZE,FALSE,L"Local\\FolderFrame.Ready." FF_BUILD_VERSION);
        if(!ready)return false;
        bool enabled=WaitForSingleObject(ready,0)==WAIT_OBJECT_0;
        CloseHandle(ready);
        return enabled;
    }
    void checkLarge(bool stop){
        AcquireSRWLockExclusive(&lock);
        if(stop)dropLarge();
        bool ready=refill||(head&&head->due<=GetTickCount64());
        ReleaseSRWLockExclusive(&lock);
        if(!ready)return;
        auto hr=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
        if(FAILED(hr)&&hr!=RPC_E_CHANGED_MODE){
            AcquireSRWLockExclusive(&lock);
            dropLarge();
            ReleaseSRWLockExclusive(&lock);
            return;
        }
        processChecks();
        if(SUCCEEDED(hr))CoUninitialize();
    }
    void processChecks(){
        CoverBatch covers;
        bool allowed=PreviewAllowed();
        auto start=GetTickCount64();
        for(unsigned i=0;i<16&&GetTickCount64()-start<180;++i){
            AcquireSRWLockExclusive(&lock);
            Pending* job;
            if(head&&head->due<=GetTickCount64()){
                job=head;
                head=job->next;
                if(!head)tail=nullptr;
            }else if(refill){
                job=refill;
                refill=job->next;
            }else{
                ReleaseSRWLockExclusive(&lock);
                break;
            }
            // Prioritize missing transparent medium entries during a burst.
            // A normal large request can also finish a postponed refill.
            bool busy=head&&head->due<=GetTickCount64();
            --pending;
            // The repair itself can render this folder again on a COM
            // worker thread. Keep this path out of the queue until it ends.
            active=job;
            ReleaseSRWLockExclusive(&lock);
            UINT recover=0;
            if(allowed&&(!job->selection||autoRepairOn())&&ProviderEnabled()&&
               LocalFolder(job->path)&&!HasCustomIcon(job->path)){
                auto hr=job->resume ? covers.update(job->path,CoverTask::RestoreLarge,&job->resume) :
                    job->selection ? covers.update(job->path,CoverTask::InspectView) :
                    covers.update(job->path,CoverTask::CheckAlpha,busy?&recover:nullptr);
                if(hr==S_OK&&!job->resume)
                    SHChangeNotify(SHCNE_UPDATEITEM,SHCNF_PATHW|SHCNF_FLUSHNOWAIT,job->path,nullptr);
            }
            AcquireSRWLockExclusive(&lock);
            active=nullptr;
            if(recover&&pending<256){
                job->resume=recover;
                job->next=refill;
                refill=job;
                ++pending;
                job=nullptr;
            }
            ReleaseSRWLockExclusive(&lock);
            if(job)HeapFree(GetProcessHeap(),0,job);
        }
    }
    void arm(HMODULE& lease){
        if(timer||!lease)return;
        timer=CreateThreadpoolTimer(Tick,this,nullptr);
        if(timer){
            library=lease;
            lease=nullptr;
            InterlockedIncrement(&instances);
            schedule();
        }
    }
    void schedule(DWORD interval=IntervalMs){
        LARGE_INTEGER delay{};
        delay.QuadPart=-10000LL*interval;
        FILETIME due{delay.LowPart,DWORD(delay.HighPart)};
        SetThreadpoolTimer(timer,&due,0,0);
    }
    bool renew(PCWSTR parent,bool group){
        for(auto& s:slots)if(s.source&&s.source->children==group&&Equal(parent,s.source->path)){
            s.last=GetTickCount64();
            s.order=++serial;
            return true;
        }
        return false;
    }
    bool queue(PCWSTR path,bool directory){
        for(unsigned i=0;i<count;++i)if(jobs[i].directory==directory&&Equal(path,jobs[i].path))return true;
        if(count==ARRAYSIZE(jobs))return false;
        auto& job=jobs[count++];
        StringCchCopyW(job.path,MAX_PATH,path);
        job.directory=directory;
        return true;
    }
    // Directory events are manual reset. With quiet watches a single
    // zero-timeout wait suffices, even during a burst of thumbnail checks.
    bool changed(){
        HANDLE events[Limit];
        DWORD n=0;
        bool due=false;
        AcquireSRWLockShared(&lock);
        const auto now=GetTickCount64();
        for(auto& s:slots)if(s.source){
            if(s.overflow||now-s.last>=LifetimeMs){due=true;break;}
            events[n++]=s.source->request.hEvent;
        }
        if(!due&&n)due=WaitForMultipleObjects(n,events,FALSE,0)!=WAIT_TIMEOUT;
        ReleaseSRWLockShared(&lock);
        return due;
    }
    void check(Slot& s,bool stop){
        AcquireSRWLockExclusive(&lock);
        auto source=s.source;
        if(!source){ReleaseSRWLockExclusive(&lock);return;}
        bool close=stop||GetTickCount64()-s.last>=LifetimeMs;
        bool overflow=s.overflow;
        if(close)s={};
        else reading=source;
        ReleaseSRWLockExclusive(&lock);
        // Only the one-shot timer drains events. A concurrent Note may
        // renew this entry but cannot evict it until collection finishes.
        if(!close){
            if(overflow&&queue(source->path,true))overflow=false;
            close=!source->collect([&](PCWSTR path,bool directory){
                if(!queue(path,directory))overflow=true;
            });
            AcquireSRWLockExclusive(&lock);
            reading=nullptr;
            if(close)s={};
            else s.overflow=overflow;
            ReleaseSRWLockExclusive(&lock);
        }
        if(close)source->close();
    }
    void dispatch(){
        if(!count)return;
        auto hr=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
        if(FAILED(hr)&&hr!=RPC_E_CHANGED_MODE){count=0;return;}
        processChanges();
        if(SUCCEEDED(hr))CoUninitialize();
    }
    void processChanges(){
        CoverBatch covers;
        // In icons-only mode keep invalidations but skip automatic decoding.
        // An explicit restoration after removal still belongs to Windows.
        const bool refresh=restoring||PreviewAllowed();
        unsigned done=0;
        ULONGLONG start=GetTickCount64();
        while(done<count&&done<16&&GetTickCount64()-start<300){
            const auto& job=jobs[done++];
            if(!(restoring?BindingRemoved():ProviderEnabled())||!LocalFolder(job.path))continue;
            // Only request new pixels for an existing cache entry. During a
            // forced extraction Windows may recursively create this provider.
            if(refresh&&!job.directory&&!HasCustomIcon(job.path)){
                covers.update(job.path,CoverTask::Refresh);
            }
            SHChangeNotify(job.directory?SHCNE_UPDATEDIR:SHCNE_UPDATEITEM,
                           SHCNF_PATHW|SHCNF_FLUSHNOWAIT,job.path,nullptr);
        }
        count-=done;
        if(count&&done)MoveMemory(jobs,jobs+done,count*sizeof(Job));
    }
    static void CALLBACK Tick(PTP_CALLBACK_INSTANCE instance,void* ctx,PTP_TIMER current){
        auto self=static_cast<DirectoryWatch*>(ctx);
        bool stop=!ProviderEnabled();
        // A missing settings EXE disables new requests immediately. Give the
        // remover a few ticks to release the binding before restoring pixels.
        if(stop&&!self->restoring&&!BindingRemoved()&&self->removalWait<5){
            ++self->removalWait;
            self->schedule();
            return;
        }
        self->removalWait=0;
        if(stop||self->changed())for(auto& s:self->slots)self->check(s,stop);
        if(stop!=self->restoring){
            self->count=0;
            self->restoring=stop;
            if(stop&&BindingRemoved()){
                AcquireSRWLockExclusive(&self->lock);
                for(auto& path:self->recent)if(path[0])self->queue(path,false);
                ReleaseSRWLockExclusive(&self->lock);
            }
        }
        self->dispatch();
        self->checkLarge(stop);
        AcquireSRWLockExclusive(&self->lock);
        bool more=self->count!=0||self->head||self->refill;
        for(auto& s:self->slots)if(s.source){more=true;break;}
        if(more){
            // Yield between batches. When no check is ready, sleep until
            // the first due item or use the regular file watch interval.
            DWORD delay=IntervalMs;
            if(self->refill)delay=20;
            else if(self->head){
                const ULONGLONG now=GetTickCount64();
                delay=self->head->due>now+20 ? DWORD(self->head->due-now) : 20;
            }
            self->schedule(delay);
            ReleaseSRWLockExclusive(&self->lock);
            return;
        }
        auto lease=self->library;
        self->library=nullptr;
        self->timer=nullptr;
        self->restoring=false;
        self->next=0;
        ZeroMemory(self->recent,sizeof(self->recent));
        ZeroMemory(self->jobs,sizeof(self->jobs));
        ReleaseSRWLockExclusive(&self->lock);
        CloseThreadpoolTimer(current);
        FreeLibraryWhenCallbackReturns(instance,lease);
        InterlockedDecrement(&instances);
    }
public:
    DirectoryWatch()=default;
    DirectoryWatch(const DirectoryWatch&)=delete;
private:
    void remember(PCWSTR path,bool large,bool selection){
        HMODULE lease=nullptr;
        AcquireSRWLockExclusive(&lock);
        if(!timer&&(large||selection)){
            // A removable drive or a read-only directory can lack a watch.
            // Lease the DLL for this check only. Do not hold the drive open.
            ReleaseSRWLockExclusive(&lock);
            GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,reinterpret_cast<PCWSTR>(&Tick),&lease);
            AcquireSRWLockExclusive(&lock);
            arm(lease);
        }
        if(timer){
            if(!selection){
                auto& slot=recent[next++%ARRAYSIZE(recent)];
                StringCchCopyW(slot,MAX_PATH,path);
            }
            if(large||selection)enqueueCheck(path,selection);
        }
        ReleaseSRWLockExclusive(&lock);
        if(lease)FreeLibrary(lease);
    }
public:
    void Rendered(PCWSTR path,UINT side){remember(path,side>coverPivot,false);}
    // Details and list views do not enumerate large previews. A real folder
    // command query gives us one extra hint. No user choice is made here.
    // Use the existing bounded, asynchronous queue, never a directory watch.
    void Selected(PCWSTR path){
        if(autoRepairOn())remember(path,false,true);
    }
    static bool GroupChildren(PCWSTR parent){
        // Avoid a subtree watch across a whole drive, profile or system tree.
        if(!LocalFolder(parent))return false;
        wchar_t special[MAX_PATH]{};
        constexpr PCWSTR names[]={L"USERPROFILE",L"SystemRoot",L"ProgramFiles",L"ProgramFiles(x86)",L"ProgramData"};
        for(auto name:names){
            auto n=GetEnvironmentVariableW(name,special,MAX_PATH);
            if(n&&n<MAX_PATH&&Equal(parent,special))return false;
        }
        auto leaf=wcsrchr(parent,L'\\');
        return leaf&&!Equal(leaf+1,L"Users")&&!Equal(leaf+1,L"AppData");
    }
    void Note(PCWSTR path,UINT kind){
        wchar_t parent[MAX_PATH]{};
        if(FAILED(StringCchCopyW(parent,MAX_PATH,path)))return;
        auto last=wcsrchr(parent,L'\\');
        if(!last)return;
        // Do not keep a removable drive open after drawing an icon.
        if(kind!=DRIVE_FIXED&&kind!=DRIVE_RAMDISK)return;
        // Never watch a drive root.
        *last=0;
        // Siblings share an already validated, open parent. Renew that
        // watch before checking special paths and ancestor attributes again.
        bool group=last>parent+2;
        if(group){
            AcquireSRWLockExclusive(&lock);
            bool known=renew(parent,true);
            ReleaseSRWLockExclusive(&lock);
            if(known)return;
            group=GroupChildren(parent);
        }
        if(!group){
            *last=L'\\';
            AcquireSRWLockExclusive(&lock);
            bool known=renew(parent,false);
            ReleaseSRWLockExclusive(&lock);
            if(known)return;
        }
        auto source=FolderEvents::open(parent,group);
        if(!source)return;
        HMODULE lease=nullptr;
        if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,reinterpret_cast<PCWSTR>(&Tick),&lease)){
            source->close();
            return;
        }
        AcquireSRWLockExclusive(&lock);
        if(!renew(parent,group)){
            arm(lease);
            if(timer){
                Slot* target=nullptr;
                for(auto& s:slots){
                    if(!s.source){target=&s;break;}
                    if(s.source!=reading&&(!target||s.order<target->order))target=&s;
                }
                if(target){
                    auto old=target->source;
                    *target={};
                    target->source=source;
                    source=old;
                    target->last=GetTickCount64();
                    target->order=++serial;
                }
            }
        }
        ReleaseSRWLockExclusive(&lock);
        if(source)source->close();
        if(lease)FreeLibrary(lease);
    }
};
}
