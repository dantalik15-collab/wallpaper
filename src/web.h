#pragma once
#include <windows.h>
#include <string>
#include <cwchar>

namespace lunarion {
inline bool isWeb(const std::wstring& path) {
    auto pos=path.find_last_of(L'.');
    return pos!=std::wstring::npos && (!_wcsicmp(path.c_str()+pos,L".html") || !_wcsicmp(path.c_str()+pos,L".htm"));
}

// The web host owns its WebView2 children. The surface belongs to Core, so
// destroying it or removing the PID also ends the host after a shell restart.
class WebPlayer {
    HWND surface_{};
    HANDLE process_{};
    ULONGLONG started_{};
    static ULONGLONG milliseconds() {
        ULONGLONG ticks{};
        QueryUnbiasedInterruptTime(&ticks); // exclude sleep and hibernation
        return ticks/10000;
    }
public:
    bool active() const { return process_!=nullptr; }
    void pause(bool paused) {
        SetPropW(surface_,L"Lunarion.Web.Pause",reinterpret_cast<HANDLE>(paused ? 1ull : 2ull));
    }
    bool open(HWND surface,const std::wstring& file) {
        if (file.find(L'"')!=std::wstring::npos) return false;
        std::wstring exe(32768,L'\0');
        auto n=GetModuleFileNameW(nullptr,exe.data(),static_cast<DWORD>(exe.size()));
        if (!n || n>=exe.size()) return false;
        exe.resize(n);
        exe.resize(exe.find_last_of(L'\\')+1);
        exe+=L"Lunarion.Web.exe";
        std::wstring cmd=L"\""+exe+L"\" --desktop "+std::to_wstring(reinterpret_cast<UINT_PTR>(surface))+L" \""+file+L"\"";
        STARTUPINFOW si{}; si.cb=sizeof(si);
        PROCESS_INFORMATION pi{};
        if (!CreateProcessW(exe.c_str(),cmd.data(),nullptr,nullptr,FALSE,0,nullptr,nullptr,&si,&pi)) return false;
        CloseHandle(pi.hThread);
        process_=pi.hProcess;
        surface_=surface;
        started_=milliseconds();
        pause(true);
        if (!SetPropW(surface,L"Lunarion.Web.Pid",ULongToHandle(pi.dwProcessId))) { close(); return false; }
        return true;
    }
    // 0 loading, 1 ready, -1 startup failure, -2 unresponsive renderer.
    int poll() {
        if (WaitForSingleObject(process_,0)!=WAIT_TIMEOUT) return -1;
        auto stamp=reinterpret_cast<UINT_PTR>(GetPropW(surface_,L"Lunarion.Web.Tick"));
        auto now=milliseconds();
        if (now-(stamp ? stamp : started_)>(stamp ? 18000u : 45000u)) {
            TerminateProcess(process_,ERROR_TIMEOUT);
            return -2;
        }
        return stamp ? 1 : 0;
    }
    void close() {
        if (!active()) return;
        RemovePropW(surface_,L"Lunarion.Web.Pid");
        CloseHandle(process_);
        process_=nullptr; surface_=nullptr;
    }
};
}
