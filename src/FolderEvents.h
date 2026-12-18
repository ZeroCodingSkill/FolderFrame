#pragma once
#include "ShellPreview.h"
#include "DirectoryId.h"

namespace ff {
// A read is issued against one local directory, with a stable buffer and a
// manual-reset event. No callback from the OS enters the DLL on completion.
// Grouping siblings avoids one HANDLE per album. We never walk the subtree.
struct FolderEvents {
    wchar_t path[MAX_PATH];
    HANDLE directory;
    OVERLAPPED request;
    DWORD data[4096];
    bool pending;
    bool children;

    bool arm(){
        constexpr DWORD filters=FILE_NOTIFY_CHANGE_FILE_NAME|FILE_NOTIFY_CHANGE_LAST_WRITE|
                                FILE_NOTIFY_CHANGE_SIZE|FILE_NOTIFY_CHANGE_ATTRIBUTES;
        HANDLE event=request.hEvent;
        request={};
        request.hEvent=event;
        ResetEvent(event);
        pending=ReadDirectoryChangesW(directory,data,sizeof data,children,filters,nullptr,&request,nullptr)!=FALSE;
        return pending;
    }
    void close(){
        if(pending){
            CancelIoEx(directory,&request);
            DWORD transferred=0;
            GetOverlappedResult(directory,&request,&transferred,TRUE);
        }
        if(request.hEvent)CloseHandle(request.hEvent);
        if(directory!=INVALID_HANDLE_VALUE)CloseHandle(directory);
        HeapFree(GetProcessHeap(),0,this);
    }
    static FolderEvents* open(PCWSTR parent,bool groupChildren){
        if(!LocalFolder(parent))return nullptr;
        auto group=static_cast<FolderEvents*>(HeapAlloc(GetProcessHeap(),HEAP_ZERO_MEMORY,sizeof(FolderEvents)));
        if(!group)return nullptr;
        group->children=groupChildren;
        StringCchCopyW(group->path,MAX_PATH,parent);
        group->directory=CreateFileW(parent,FILE_LIST_DIRECTORY,
            FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,nullptr,OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS|FILE_FLAG_OVERLAPPED|FILE_FLAG_OPEN_REPARSE_POINT,nullptr);
        BY_HANDLE_FILE_INFORMATION info{};
        if(group->directory==INVALID_HANDLE_VALUE||!GetFileInformationByHandle(group->directory,&info)||
           (info.dwFileAttributes&skip)||!(info.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)||
           !(group->request.hEvent=CreateEventW(nullptr,TRUE,FALSE,nullptr))||!group->arm()){
            group->close();
            return nullptr;
        }
        return group;
    }
    // A relative notification can identify a file in this directory or in
    // one immediate child. Never promote a grandchild image to an ancestor.
    static bool Album(PCWSTR base,PCWSTR name,UINT length,wchar_t* album){
        if(!name||!length||length>=MAX_PATH)return false;
        wchar_t relative[MAX_PATH]{};
        CopyMemory(relative,name,length*sizeof(wchar_t));
        if(UINT(lstrlenW(relative))!=length||wcspbrk(relative,L"*?:\"<>|/"))return false;
        auto slash=wcschr(relative,L'\\');
        PCWSTR file=slash?slash+1:relative;
        if(!*file||wcschr(file,L'\\'))return false;
        auto dot=wcsrchr(file,L'.');
        if((dot==file||FormatOf(dot)==Format::None)&&
           !NameEquals(file,size_t(relative+length-file),L"desktop.ini"))return false;
        if(!slash)return SUCCEEDED(StringCchCopyW(album,MAX_PATH,base));
        *slash=0;
        if(slash==relative||slash[-1]==L'.'||slash[-1]==L' ')return false;
        return Join(album,base,relative);
    }
    template<class Event>
    bool collect(Event emit){
        DWORD wait=WaitForSingleObject(request.hEvent,0);
        if(wait==WAIT_TIMEOUT)return true;
        if(wait!=WAIT_OBJECT_0)return false;
        DWORD bytes=0;
        bool ok=GetOverlappedResult(directory,&request,&bytes,FALSE)!=FALSE;
        auto error=ok?ERROR_SUCCESS:GetLastError();
        if(error==ERROR_IO_INCOMPLETE)return true;
        pending=false;
        if(!ok&&error!=ERROR_NOTIFY_ENUM_DIR&&error!=ERROR_OPERATION_ABORTED)return false;
        if(!bytes||bytes>sizeof data)emit(path,true);
        else {
            const DWORD header=FIELD_OFFSET(FILE_NOTIFY_INFORMATION,FileName);
            DWORD offset=0;
            while(offset<=bytes&&bytes-offset>=header){
                auto entry=reinterpret_cast<const FILE_NOTIFY_INFORMATION*>(reinterpret_cast<const BYTE*>(data)+offset);
                DWORD left=bytes-offset;
                DWORD step=entry->NextEntryOffset;
                if((step&&(step>left||step<header||step%4))||entry->FileNameLength%2||
                   entry->FileNameLength>(step?step:left)-header){emit(path,true);break;}
                wchar_t album[MAX_PATH]{};
                if(Album(path,entry->FileName,entry->FileNameLength/sizeof(wchar_t),album)&&
                   (children!=Equal(path,album)))emit(album,false);
                if(!step)break;
                offset+=step;
            }
        }
        return arm();
    }
};

}
