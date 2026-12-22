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

Foreground foregroundOnPrimary(const Preferences& prefs) {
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
    const bool maximized = IsZoomed(foreground) &&
        (GetWindowLongPtrW(foreground, GWL_STYLE) & WS_CAPTION) == WS_CAPTION;
    const auto monitor = MonitorFromWindow(foreground, MONITOR_DEFAULTTONEAREST);
    const bool primary = monitor == MonitorFromPoint({0,0}, MONITOR_DEFAULTTOPRIMARY);
    const bool covered = maximized ? primary && prefs.pauseMaximized : covers(bounds(r), bounds(primaryBounds()));
    if (!covered && (!primary || prefs.rules.empty())) return Foreground::normal;

    // Cache the name, never the decision. Rules can change while the same
    // program stays in front, and a window can move or leave full screen.
    const DWORD pid = process(foreground);
    static DWORD cachedPid{};
    static HWND cachedWindow{};
    static std::wstring exe;
    if (foreground != cachedWindow || pid != cachedPid) {
        cachedPid = pid;
        cachedWindow = foreground;
        exe.clear();
        HANDLE app = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
        if (app) {
            wchar_t path[1024]{};
            DWORD size = 1024;
            if (QueryFullProcessImageNameW(app, 0, path, &size)) {
                const auto slash = std::wcsrchr(path, L'\\');
                exe = slash ? slash + 1 : path;
            }
            CloseHandle(app);
        }
    }
    if (!_wcsicmp(exe.c_str(), L"SnippingTool.exe") || !_wcsicmp(exe.c_str(), L"ScreenClippingHost.exe"))
        return Foreground::capture;
    if (!exe.empty()) {
        size_t start{};
        while (start < prefs.rules.size()) {
            const auto end = prefs.rules.find(L'\n', start);
            const auto length = (end == std::wstring::npos ? prefs.rules.size() : end) - start;
            if (length == exe.size() + 1 &&
                !_wcsnicmp(exe.c_str(), prefs.rules.c_str() + start + 1, exe.size()))
                return prefs.rules[start] == '+' ? Foreground::fullscreen : Foreground::normal;
            if (end == std::wstring::npos) break;
            start = end + 1;
        }
    }
    return covered ? Foreground::fullscreen : Foreground::normal;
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
