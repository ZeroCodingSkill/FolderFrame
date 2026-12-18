#pragma once
#include "Preview.h"
#include "ComServer.h"
#include <wincrypt.h>
#include "ShellIds.h"
#include <RemovalHash.h>
#include <BuildVersion.h>

namespace ff {
// Recovery is reached only after an actual missing file error. No command,
// program name or arguments come from the registry or the selected folder.
namespace removal {
inline bool normalUser(){
    HANDLE token=nullptr;
    if(OpenThreadToken(GetCurrentThread(),TOKEN_QUERY,TRUE,&token)){
        CloseHandle(token);
        return false;
    }
    if(GetLastError()!=ERROR_NO_TOKEN||
       !OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&token))return false;
    TOKEN_ELEVATION elevation{};
    DWORD bytes=0;
    bool ok=GetTokenInformation(token,TokenElevation,&elevation,sizeof(elevation),&bytes)&&
            !elevation.TokenIsElevated;
    CloseHandle(token);
    return ok;
}
__declspec(noinline) inline bool verified(HANDLE file){
    LARGE_INTEGER size{};
    BY_HANDLE_FILE_INFORMATION info{};
    if(!GetFileInformationByHandle(file,&info)||
       (info.dwFileAttributes&(FILE_ATTRIBUTE_DIRECTORY|FILE_ATTRIBUTE_REPARSE_POINT|FILE_ATTRIBUTE_OFFLINE))||
       !GetFileSizeEx(file,&size)||size.QuadPart<=0||size.QuadPart>16*1024*1024)return false;
    HCRYPTPROV provider=0;
    HCRYPTHASH hash=0;
    if(!CryptAcquireContextW(&provider,nullptr,nullptr,PROV_RSA_AES,CRYPT_VERIFYCONTEXT))return false;
    bool ok=CryptCreateHash(provider,CALG_SHA_256,0,0,&hash)!=FALSE;
    BYTE block[1024]{},digest[32]{};
    DWORD total=0,bytes=0;
    while(ok&&total<size.QuadPart){
        ok=ReadFile(file,block,sizeof(block),&bytes,nullptr)&&bytes&&CryptHashData(hash,block,bytes,0);
        total+=bytes;
    }
    bytes=sizeof(digest);
    ok=ok&&total==size.QuadPart&&CryptGetHashParam(hash,HP_HASHVAL,digest,&bytes,0)&&bytes==sizeof(digest);
    if(hash)CryptDestroyHash(hash);
    CryptReleaseContext(provider,0);
    constexpr wchar_t digits[]=L"0123456789ABCDEF";
    constexpr wchar_t expected[]=FF_REMOVE_SHA256;
    static_assert(ARRAYSIZE(expected)==65,"Expected SHA-256");
    for(unsigned i=0;ok&&i<sizeof(digest);++i)
        ok=digits[digest[i]>>4]==expected[2*i]&&digits[digest[i]&15]==expected[2*i+1];
    return ok;
}
__declspec(noinline) inline bool directory(HMODULE module,wchar_t* bin){
    wchar_t path[MAX_PATH]{};
    auto n=GetModuleFileNameW(module,path,MAX_PATH);
    if(!n||n>=MAX_PATH)return false;
#ifdef FF_RECOVERY_FIXTURE
    wchar_t root[MAX_PATH]{};
    if(!FixtureRoot(path,root)||!Join(bin,root,FF_INSTALL_FOLDER))return false;
#else
    wchar_t expected[MAX_PATH]{};
    if(!normalUser())return false;
    PWSTR root=nullptr;
    HRESULT hr=SHGetKnownFolderPath(FOLDERID_LocalAppData,KF_FLAG_DONT_VERIFY,nullptr,&root);
    bool ok=SUCCEEDED(hr)&&root&&Join(bin,root,FF_INSTALL_FOLDER);
    CoTaskMemFree(root);
#ifdef FF_AUTO_HOST
    constexpr PCWSTR fileName=L"FolderFrame-Refresh.exe";
#else
    constexpr PCWSTR fileName=L"FolderFrameDirectory.dll";
#endif
    if(!ok||!Join(expected,bin,fileName)||!Equal(path,expected))return false;
#endif
    return LocalFolder(bin)&&VolumeKind(bin)==DRIVE_FIXED;
}
__declspec(noinline) inline HANDLE launch(HMODULE module){
    wchar_t bin[MAX_PATH]{},exe[MAX_PATH]{},system[MAX_PATH]{},line[MAX_PATH+40]{};
    if(!directory(module,bin)||!Join(exe,bin,L"FolderFrame-Uninstall.exe")||
       FAILED(StringCchPrintfW(line,ARRAYSIZE(line),L"%ls.config",exe)))return nullptr;
    if(GetFileAttributesW(line)!=INVALID_FILE_ATTRIBUTES||GetLastError()!=ERROR_FILE_NOT_FOUND)return nullptr;
    auto n=GetSystemDirectoryW(system,MAX_PATH);
    if(!n||n>=MAX_PATH)return nullptr;
#ifdef FF_RECOVERY_FIXTURE
    constexpr PCWSTR option=L"--fixture-missing";
#else
    constexpr PCWSTR option=L"--restore-missing";
#endif
    if(FAILED(StringCchPrintfW(line,ARRAYSIZE(line),L"\"%ls\" %ls",exe,option)))return nullptr;
    // Hold a read-only lease through process creation to prevent replacement.
    HANDLE file=CreateFileW(exe,GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,
                            FILE_FLAG_OPEN_REPARSE_POINT,nullptr);
    if(file==INVALID_HANDLE_VALUE)return nullptr;
    STARTUPINFOW start{};
    start.cb=sizeof(start);
    PROCESS_INFORMATION process{};
    if(verified(file)&&CreateProcessW(exe,line,nullptr,nullptr,FALSE,0,nullptr,system,&start,&process))
        CloseHandle(process.hThread);
    CloseHandle(file);
    return process.hProcess;
}
static volatile LONG64 retryAt=0;
static volatile LONG running=0;
static void CALLBACK run(PTP_CALLBACK_INSTANCE callback,void* context){
    auto module=static_cast<HMODULE>(context);
    auto hr=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
    HANDLE child=launch(module);
#ifdef FF_RECOVERY_FIXTURE
    FixtureChild(child);
#endif
    if(child)CloseHandle(child);
    if(SUCCEEDED(hr))CoUninitialize();
    InterlockedExchange64(&retryAt,LONG64(GetTickCount64()+15000));
    InterlockedExchange(&running,0);
    FreeLibraryWhenCallbackReturns(callback,module);
    InterlockedDecrement(&instances);
}
}
inline void QueueRecovery(){
    using namespace removal;
    if(LONG64(GetTickCount64())<InterlockedCompareExchange64(&retryAt,0,0)||
       InterlockedCompareExchange(&running,1,0))return;
    HMODULE module=nullptr;
    if(GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,reinterpret_cast<PCWSTR>(&run),&module)){
        InterlockedIncrement(&instances);
        if(TrySubmitThreadpoolCallback(run,module,nullptr))return;
        InterlockedDecrement(&instances);
        FreeLibrary(module);
    }
    InterlockedExchange(&running,0);
}
}
