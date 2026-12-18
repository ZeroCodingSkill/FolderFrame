#pragma once
#include <windows.h>
#include <BuildVersion.h>

namespace ff {
constexpr wchar_t directoryGuid[]=FF_DIRECTORY_GUID;
constexpr wchar_t directoryKey[]=L"Software\\Classes\\CLSID\\" FF_DIRECTORY_GUID;
constexpr wchar_t bindingKey[]=L"Software\\Classes\\Directory\\shellex\\{E357FCCD-A995-4576-B01F-234630154E96}";
constexpr wchar_t directoryOwner[]=L"FolderFrame.Explorer." FF_BUILD_VERSION;
constexpr CLSID directoryId=FF_DIRECTORY_CLSID;

// Honor removal for objects already held by the shell. No library list,
// folder allowlist or UI language is involved in choosing a preview.
inline bool OwnsDirectoryBinding(){
    wchar_t id[40]{};
    DWORD bytes=sizeof(id);
    return !RegGetValueW(HKEY_CURRENT_USER,bindingKey,nullptr,RRF_RT_REG_SZ,nullptr,id,&bytes)&&
           CompareStringOrdinal(directoryGuid,-1,id,-1,TRUE)==CSTR_EQUAL;
}
inline bool ProviderEnabled(){
    if(!OwnsDirectoryBinding())return false;
    // Recheck the live registration on every request. The owner and the
    // settings path live under the same key and share one read-only handle.
    HKEY key=nullptr;
    if(RegOpenKeyExW(HKEY_CURRENT_USER,directoryKey,0,KEY_QUERY_VALUE,&key))return false;
    wchar_t owner[64]{};
    wchar_t app[MAX_PATH]{};
    DWORD ownerBytes=sizeof(owner),bytes=sizeof(app);
    const bool valid=!RegGetValueW(key,nullptr,L"Owner",RRF_RT_REG_SZ,nullptr,owner,&ownerBytes)&&
        CompareStringOrdinal(directoryOwner,-1,owner,-1,FALSE)==CSTR_EQUAL&&
        !RegGetValueW(key,nullptr,L"SettingsApp",RRF_RT_REG_SZ,nullptr,app,&bytes);
    RegCloseKey(key);
    // The settings path is a presence check only. It is never executed.
    if(!valid||bytes<16)return false;
    const auto length=lstrlenW(app);
    if(bytes!=(length+1)*sizeof(wchar_t)||app[1]!=L':'||app[2]!=L'\\'||
       CompareStringOrdinal(app+length-4,-1,L".exe",-1,TRUE)!=CSTR_EQUAL)return false;
    wchar_t drive[]={app[0],L':',L'\\',0};
    if(GetDriveTypeW(drive)!=DRIVE_FIXED)return false;
    DWORD flags=GetFileAttributesW(app);
    if(flags!=INVALID_FILE_ATTRIBUTES)
        return !(flags&(FILE_ATTRIBUTE_DIRECTORY|FILE_ATTRIBUTE_REPARSE_POINT|FILE_ATTRIBUTE_OFFLINE));
#ifdef FF_QUEUE_RECOVERY
    auto error=GetLastError();
    if(error==ERROR_FILE_NOT_FOUND||error==ERROR_PATH_NOT_FOUND)QueueRecovery();
#endif
    return false;
}
inline bool BindingRemoved(){
    wchar_t value[40]{};
    DWORD bytes=sizeof(value);
    auto error=RegGetValueW(HKEY_CURRENT_USER,bindingKey,nullptr,RRF_RT_REG_SZ,nullptr,value,&bytes);
    return error==ERROR_FILE_NOT_FOUND||error==ERROR_PATH_NOT_FOUND;
}
}
