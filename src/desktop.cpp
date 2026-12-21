#include "desktop.h"
#include "policy.h"
#include <dwmapi.h>
#include <cwchar>

namespace lunarion {
namespace {
DWORD process(HWND window) {
    DWORD id{};
    GetWindowThreadProcessId(window, &id);
    return id;
}

RECT primaryBounds() {
    MONITORINFO info{};
    info.cbSize = sizeof(info);
    GetMonitorInfoW(MonitorFromPoint({0, 0}, MONITOR_DEFAULTTOPRIMARY), &info);
    return info.rcMonitor;
}

Bounds bounds(RECT r) { return {r.left, r.top, r.right, r.bottom}; }

struct Shell {
    DWORD pid;
    HWND host{};
    HWND icons{};
};

BOOL CALLBACK findWorker(HWND top, LPARAM arg) {
    auto& shell = *reinterpret_cast<Shell*>(arg);
    if (process(top) != shell.pid) return TRUE;
    HWND icons = FindWindowExW(top, nullptr, L"SHELLDLL_DefView", nullptr);
    if (!icons) return TRUE;
    // In the classic layout, the next WorkerW below the icon host draws the background.
    HWND worker = top;
    while ((worker = FindWindowExW(nullptr, worker, L"WorkerW", nullptr))) {
        if (process(worker) == shell.pid && !FindWindowExW(worker, nullptr, L"SHELLDLL_DefView", nullptr)) {
            shell.host = worker;
            shell.icons = icons;
            return FALSE;
        }
    }
    return TRUE;
}
}

Foreground foregroundOnPrimary() {
    HWND foreground = GetForegroundWindow();
    if (!foreground || foreground == GetShellWindow() || foreground == GetDesktopWindow() ||
        process(foreground) == GetCurrentProcessId() ||
        !IsWindowVisible(foreground) || IsIconic(foreground)) return Foreground::normal;
    wchar_t name[128]{};
    GetClassNameW(foreground, name, 128);
    if (!std::wcscmp(name, L"Progman") || !std::wcscmp(name, L"WorkerW") ||
        !std::wcscmp(name, L"Shell_TrayWnd") || !std::wcscmp(name, L"Shell_SecondaryTrayWnd")) return Foreground::normal;
    RECT r{};
    if (FAILED(DwmGetWindowAttribute(foreground, DWMWA_EXTENDED_FRAME_BOUNDS, &r, sizeof(r))) &&
        !GetWindowRect(foreground, &r)) return Foreground::normal;
    // A normal maximized window on a monitor with a hidden taskbar can fill the screen.
    if (IsZoomed(foreground) && (GetWindowLongPtrW(foreground, GWL_STYLE) & WS_CAPTION) == WS_CAPTION)
        return Foreground::normal;
    if (!covers(bounds(r), bounds(primaryBounds()))) return Foreground::normal;

    // Resolve the name only for a new full-screen foreground window. No hooks
    // or access to the captured image. Discard the full path immediately.
    const DWORD pid = process(foreground);
    static DWORD cachedPid{};
    static HWND cachedWindow{};
    static Foreground cachedResult{};
    if (foreground == cachedWindow && pid == cachedPid) return cachedResult;
    cachedPid = pid;
    cachedWindow = foreground;
    cachedResult = Foreground::fullscreen;
    HANDLE app = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (app) {
        wchar_t path[1024]{};
        DWORD size = 1024;
        if (QueryFullProcessImageNameW(app, 0, path, &size)) {
            const auto slash = std::wcsrchr(path, L'\\');
            const auto exe = slash ? slash + 1 : path;
            if (!_wcsicmp(exe, L"SnippingTool.exe") || !_wcsicmp(exe, L"ScreenClippingHost.exe"))
                cachedResult = Foreground::capture;
        }
        CloseHandle(app);
    }
    return cachedResult;
}

bool Desktop::attach(HINSTANCE instance) {
    HWND progman = FindWindowW(L"Progman", nullptr);
    if (!progman || !GetShellWindow()) return false;
    Shell shell{process(progman)};
    if (!shell.pid || shell.pid != process(GetShellWindow())) return false;
    // Explorer's wallpaper host is undocumented. Never fall back to a top-level overlay.
    DWORD_PTR ignored{};
    SendMessageTimeoutW(progman, 0x052C, 0xD, 0x1,
                        SMTO_ABORTIFHUNG | SMTO_BLOCK, 800, &ignored);
    HWND view = FindWindowExW(progman, nullptr, L"SHELLDLL_DefView", nullptr);
    const bool raised = view && (GetWindowLongPtrW(progman, GWL_EXSTYLE) & WS_EX_NOREDIRECTIONBITMAP);
    if (raised) {
        // Windows 11 raised desktop: insert beneath the icon view but above the background.
        shell.host = progman;
        shell.icons = view;
    } else {
        EnumWindows(findWorker, reinterpret_cast<LPARAM>(&shell));
    }
    if (!shell.host || !shell.icons) return false;

    RECT target = primaryBounds();
    if (IsRectEmpty(&target)) return false;
    MapWindowPoints(nullptr, shell.host, reinterpret_cast<POINT*>(&target), 2);
    const DWORD ex = WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | (raised ? WS_EX_LAYERED : 0);
    surface_ = CreateWindowExW(ex, L"Lunarion.Surface", L"", WS_CHILD | WS_CLIPSIBLINGS,
                               0, 0, 0, 0, shell.host, nullptr, instance, nullptr);
    if (!surface_) return false;
    host_ = shell.host;
    icons_ = shell.icons;
    explorer_ = shell.pid;
    if ((raised && !SetLayeredWindowAttributes(surface_, 0, 255, LWA_ALPHA)) ||
        !SetWindowPos(surface_, raised ? view : HWND_TOP, target.left, target.top,
                      target.right - target.left, target.bottom - target.top, SWP_NOACTIVATE)) {
        detach();
        return false;
    }
    return true;
}

bool Desktop::valid() const {
    return surface_ && process(surface_) == GetCurrentProcessId() && GetParent(surface_) == host_ &&
           process(host_) == explorer_ && process(icons_) == explorer_ &&
           process(GetShellWindow()) == explorer_;
}

void Desktop::detach() {
    if (surface_ && process(surface_) == GetCurrentProcessId()) DestroyWindow(surface_);
    surface_ = host_ = icons_ = nullptr;
    explorer_ = 0;
}
}
