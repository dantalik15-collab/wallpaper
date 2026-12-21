#include "desktop.h"
#include "player.h"
#include "policy.h"

#include <shellapi.h>
#include <shobjidl.h>
#include <wtsapi32.h>
#include <powrprof.h>
#include <dbt.h>
#include <cwchar>
#include <string>
#include <utility>
#include <mferror.h>

namespace lunarion {
namespace {
constexpr UINT trayMessage = WM_APP + 1;
constexpr UINT chooseMessage = WM_APP + 3;
constexpr UINT_PTR heartbeat = 1;
constexpr wchar_t controllerClass[] = L"Lunarion.Controller";
enum Command : UINT { choose = 1, pauseToggle, stop, exitApp };

void error(HWND owner, const wchar_t* text, HRESULT code = S_OK) {
    std::wstring message(text);
    if (FAILED(code)) {
        wchar_t number[32]{};
        swprintf_s(number, L"\n\nHRESULT 0x%08lX", static_cast<unsigned long>(code));
        message += number;
    }
    MessageBoxW(owner, message.c_str(), L"Lunarion", MB_OK | MB_ICONERROR);
}

const wchar_t* mediaReason(MediaEvent event) {
    if (event.type == MF_MEDIA_ENGINE_EVENT_RESOURCELOST)
        return L"Windows потеряла устройство вывода видео.";
    switch (event.result) {
    case MF_E_TOPO_CODEC_NOT_FOUND:
        return L"Windows не нашла декодер для этого файла. Проверьте кодек видеодорожки.";
    case MF_E_UNSUPPORTED_BYTESTREAM_TYPE:
    case MF_E_INVALID_FILE_FORMAT:
        return L"Windows не распознала формат файла. Проверьте контейнер MP4.";
    case E_ACCESSDENIED:
        return L"Windows отказала в доступе к файлу.";
    case HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND):
    case HRESULT_FROM_WIN32(ERROR_PATH_NOT_FOUND):
        return L"Windows не нашла видео. Проверьте путь к файлу.";
    case MF_E_NO_AUDIO_PLAYBACK_DEVICE:
        return L"Windows не нашла устройство воспроизведения звука.";
    }
    switch (event.mediaError) {
    case MF_MEDIA_ENGINE_ERR_SRC_NOT_SUPPORTED: return L"Windows не смогла открыть этот источник видео.";
    case MF_MEDIA_ENGINE_ERR_DECODE: return L"Windows сообщила об ошибке декодирования.";
    case MF_MEDIA_ENGINE_ERR_ENCRYPTED: return L"Файл защищён. Выберите видео без защиты.";
    default: return L"Media Foundation не смогла воспроизвести видео.";
    }
}

HRESULT pickVideo(HWND owner, std::wstring& path) {
    Microsoft::WRL::ComPtr<IFileOpenDialog> dialog;
    HRESULT hr = CoCreateInstance(CLSID_FileOpenDialog, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&dialog));
    if (FAILED(hr)) return hr;
    const COMDLG_FILTERSPEC filter{L"Видео MP4 (H.264)", L"*.mp4"};
    dialog->SetTitle(L"Lunarion — выбрать видеообои");
    dialog->SetOptions(FOS_FORCEFILESYSTEM | FOS_FILEMUSTEXIST | FOS_PATHMUSTEXIST | FOS_NOCHANGEDIR);
    dialog->SetFileTypes(1, &filter);
    hr = dialog->Show(owner);
    if (FAILED(hr)) return hr;
    Microsoft::WRL::ComPtr<IShellItem> selected;
    hr = dialog->GetResult(&selected);
    if (FAILED(hr)) return hr;
    PWSTR name = nullptr;
    hr = selected->GetDisplayName(SIGDN_FILESYSPATH, &name);
    if (SUCCEEDED(hr)) path = name;
    CoTaskMemFree(name);
    return hr;
}

bool validVideo(const std::wstring& path) {
    if (path.size() < 5 || _wcsicmp(path.c_str() + path.size() - 4, L".mp4")) return false;
    const DWORD flags = GetFileAttributesW(path.c_str());
    return flags != INVALID_FILE_ATTRIBUTES && !(flags & FILE_ATTRIBUTE_DIRECTORY);
}

class App {
    HINSTANCE instance_;
    HWND owner_{};
    UINT taskbarCreated_{};
    NOTIFYICONDATAW icon_{};
    HPOWERNOTIFY power_{};
    Desktop desktop_;
    Player player_;
    PauseState pause_;
    std::wstring path_;
    std::wstring firstFailure_;
    bool trayVisible_{};
    bool ready_{};
    bool picking_{};
    bool paused_{true};
    bool failed_{};
    unsigned retries_{};
    ULONGLONG deadline_{};

    const wchar_t* status() const {
        if (failed_) return L"Ошибка воспроизведения";
        if (path_.empty()) return L"Обои отключены";
        if (pause_.manual) return L"Пауза вручную";
        if (pause_.locked || pause_.suspended || pause_.displayOff) return L"Экран неактивен";
        if (pause_.fullscreen) return L"Пауза — полноэкранное окно";
        return ready_ ? L"Воспроизведение" : L"Подготовка видео";
    }

    void updateTray() {
        const std::wstring label = std::wstring(L"Lunarion · ") + status();
        if (trayVisible_ && label == icon_.szTip) return;
        wcscpy_s(icon_.szTip, label.c_str());
        trayVisible_ = Shell_NotifyIconW(trayVisible_ ? NIM_MODIFY : NIM_ADD, &icon_) != FALSE;
    }

    void clearSurface() {
        ready_ = false;
        paused_ = true;
        deadline_ = 0;
        player_.close();
        desktop_.detach();
    }

    void fail(const wchar_t* reason, HRESULT hr = S_OK) {
        clearSurface();
        failed_ = true;
        path_.clear();
        updateTray();
        error(owner_, reason, hr);
    }

    void playbackFailure(const wchar_t* reason, MediaEvent event) {
        wchar_t detail[160]{};
        swprintf_s(detail, L"%ls · событие %lu · MF %u · HRESULT 0x%08lX",
                   player_.gpuRequested() ? L"DXGI" : L"Система", event.type,
                   static_cast<unsigned>(event.mediaError), static_cast<unsigned long>(event.result));
        if (player_.gpuRequested()) {
            firstFailure_ = std::wstring(detail) + L"\n";
            load(false);
            return;
        }
        const auto message = std::wstring(reason) + L"\n\n" + firstFailure_ + detail +
            L"\n\nДля проверки выберите Lunarion-Test.mp4 из архива.";
        fail(message.c_str());
    }

    void syncPlayback() {
        if (ready_ && pause_.paused() != paused_) {
            const bool requested = pause_.paused();
            const HRESULT hr = player_.pause(requested);
            if (FAILED(hr)) {
                playbackFailure(L"Не удалось изменить состояние плеера.", {0, 0, hr});
                return;
            }
            paused_ = requested;
        }
        updateTray();
    }

    void load(bool gpu) {
        ready_ = false;
        paused_ = true;
        if (gpu) firstFailure_.clear();
        const HRESULT hr = player_.open(owner_, desktop_.window(), path_.c_str(), gpu);
        if (FAILED(hr)) {
            playbackFailure(L"Не удалось открыть файл или запустить плеер.", {0, 0, hr});
            return;
        }
        deadline_ = GetTickCount64() + 20000;
        updateTray();
    }

    void attach() {
        if (path_.empty()) return;
        clearSurface();
        if (!desktop_.attach(instance_)) {
            if (++retries_ >= 10)
                fail(L"Проводник не предоставил поверхность рабочего стола. Попробуйте выбрать файл ещё раз.");
            return;
        }
        SetWindowLongPtrW(desktop_.window(), GWLP_USERDATA, reinterpret_cast<LONG_PTR>(this));
        load(true);
    }

    void select(std::wstring path) {
        if (!validVideo(path)) {
            error(owner_, L"Выберите существующий файл MP4 с видеодорожкой H.264.");
            return;
        }
        failed_ = false;
        retries_ = 0;
        pause_.manual = false;
        path_ = std::move(path);
        attach();
    }

    void browse() {
        if (picking_) return;
        picking_ = true;
        std::wstring file;
        const HRESULT hr = pickVideo(owner_, file);
        if (SUCCEEDED(hr)) select(std::move(file));
        else if (hr != HRESULT_FROM_WIN32(ERROR_CANCELLED))
            error(owner_, L"Не удалось открыть окно выбора файла.", hr);
        picking_ = false;
    }

    void menu() {
        if (picking_) return;
        const HMENU popup = CreatePopupMenu();
        if (!popup) return;
        const UINT disabled = path_.empty() ? MF_GRAYED : MF_ENABLED;
        AppendMenuW(popup, MF_GRAYED, 0, status());
        AppendMenuW(popup, MF_SEPARATOR, 0, nullptr);
        AppendMenuW(popup, MF_STRING, choose, L"Выбрать видео…");
        AppendMenuW(popup, MF_STRING | disabled, pauseToggle,
                    pause_.manual ? L"Снять ручную паузу" : L"Пауза вручную");
        AppendMenuW(popup, MF_STRING | disabled, stop, L"Вернуть фон Windows");
        AppendMenuW(popup, MF_SEPARATOR, 0, nullptr);
        AppendMenuW(popup, MF_STRING, exitApp, L"Выйти из Lunarion");
        POINT position{};
        GetCursorPos(&position);
        SetForegroundWindow(owner_);
        const auto command = TrackPopupMenu(popup, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY,
                                             position.x, position.y, 0, owner_, nullptr);
        DestroyMenu(popup);
        PostMessageW(owner_, WM_NULL, 0, 0);
        switch (command) {
        case choose: browse(); break;
        case pauseToggle:
            pause_.manual = !pause_.manual;
            syncPlayback();
            break;
        case stop:
            path_.clear();
            clearSurface();
            updateTray();
            break;
        case exitApp: PostQuitMessage(0); break;
        }
    }

    void mediaEvent(MediaEvent notice) {
        const auto event = notice.type;
        if (!desktop_.valid()) return;
        if (event == MF_MEDIA_ENGINE_EVENT_CANPLAY || event == MF_MEDIA_ENGINE_EVENT_FORMATCHANGE) {
            if (!ready_ && event != MF_MEDIA_ENGINE_EVENT_CANPLAY) return;
            const HRESULT hr = player_.resize(desktop_.window());
            if (FAILED(hr)) {
                playbackFailure(hr == MF_E_INVALIDMEDIATYPE ? L"Нет доступной видеодорожки."
                                                           : L"Ошибка вывода на рабочий стол.", {event, 0, hr});
                return;
            }
            if (!ready_) {
                deadline_ = 0;
                retries_ = 0;
                ready_ = true;
                pause_.fullscreen = fullscreenOnPrimary();
                ShowWindow(desktop_.window(), SW_SHOWNOACTIVATE);
                syncPlayback();
            }
        } else {
            const auto detail = player_.details(notice);
            playbackFailure(mediaReason(detail), detail);
        }
    }

    void tick() {
        if (!path_.empty()) {
            if (!desktop_.valid()) attach();
            else if (deadline_ && GetTickCount64() >= deadline_) {
                playbackFailure(L"Истекло время ожидания видео.", {0, 0, HRESULT_FROM_WIN32(ERROR_TIMEOUT)});
            }
            if (!pause_.suspended && !pause_.displayOff && !pause_.locked)
                pause_.fullscreen = fullscreenOnPrimary();
        }
        syncPlayback();
    }

    LRESULT handle(UINT msg, WPARAM w, LPARAM l) {
        if (taskbarCreated_ && msg == taskbarCreated_) {
            trayVisible_ = false;
            updateTray();
            if (!desktop_.valid()) attach();
            return 0;
        }
        switch (msg) {
        case chooseMessage: browse(); return 0;
        case trayMessage:
            if (l == WM_RBUTTONUP || l == WM_LBUTTONUP) menu();
            return 0;
        case mediaMessage:
            if (player_.current(w)) mediaEvent(MediaEvent::unpack(l));
            return 0;
        case WM_DISPLAYCHANGE:
            clearSurface(); // reattach with the new primary display geometry on the next tick
            return 0;
        case WM_TIMER:
            if (w == heartbeat) tick();
            return 0;
        case WM_WTSSESSION_CHANGE:
            if (w == WTS_SESSION_LOCK || w == WTS_SESSION_UNLOCK) {
                pause_.locked = w == WTS_SESSION_LOCK;
                tick();
            }
            return 0;
        case WM_POWERBROADCAST:
            if (w == PBT_APMSUSPEND) pause_.suspended = true;
            if (w == PBT_APMRESUMEAUTOMATIC || w == PBT_APMRESUMESUSPEND) pause_.suspended = false;
            if (w == PBT_POWERSETTINGCHANGE && l) {
                auto setting = reinterpret_cast<const POWERBROADCAST_SETTING*>(l);
                if (setting->PowerSetting == GUID_CONSOLE_DISPLAY_STATE && setting->DataLength == sizeof(DWORD))
                    pause_.displayOff = setting->Data[0] == 0;
            }
            syncPlayback();
            return TRUE;
        case WM_CLOSE: PostQuitMessage(0); return 0;
        }
        return DefWindowProcW(owner_, msg, w, l);
    }

    static LRESULT CALLBACK controlProc(HWND window, UINT msg, WPARAM w, LPARAM l) {
        if (msg == WM_NCCREATE) {
            auto app = static_cast<App*>(reinterpret_cast<CREATESTRUCTW*>(l)->lpCreateParams);
            app->owner_ = window;
            SetWindowLongPtrW(window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(app));
        }
        auto app = reinterpret_cast<App*>(GetWindowLongPtrW(window, GWLP_USERDATA));
        return app ? app->handle(msg, w, l) : DefWindowProcW(window, msg, w, l);
    }

    static LRESULT CALLBACK surfaceProc(HWND window, UINT msg, WPARAM w, LPARAM l) {
        if (msg == WM_NCHITTEST) return HTTRANSPARENT;
        if (msg == WM_MOUSEACTIVATE) return MA_NOACTIVATE;
        if (msg == WM_ERASEBKGND) return 1;
        if (msg == WM_PAINT) {
            PAINTSTRUCT paint{};
            BeginPaint(window, &paint);
            EndPaint(window, &paint);
            auto app = reinterpret_cast<App*>(GetWindowLongPtrW(window, GWLP_USERDATA));
            if (app && app->ready_) app->player_.repaint();
            return 0;
        }
        return DefWindowProcW(window, msg, w, l);
    }
public:
    explicit App(HINSTANCE instance) : instance_(instance) {}
    ~App() {
        if (!owner_) return;
        KillTimer(owner_, heartbeat);
        if (power_) UnregisterPowerSettingNotification(power_);
        WTSUnRegisterSessionNotification(owner_);
        Shell_NotifyIconW(NIM_DELETE, &icon_);
        clearSurface();
        DestroyWindow(owner_);
    }

    int run(const wchar_t* input) {
        WNDCLASSW cls{};
        cls.hInstance = instance_;
        cls.lpfnWndProc = controlProc;
        cls.lpszClassName = controllerClass;
        if (!RegisterClassW(&cls)) return 1;
        cls.lpfnWndProc = surfaceProc;
        cls.lpszClassName = L"Lunarion.Surface";
        if (!RegisterClassW(&cls)) return 1;
        // Hidden top-level window survives the loss of Explorer's child window.
        if (!CreateWindowExW(WS_EX_TOOLWINDOW, controllerClass, L"Lunarion", WS_POPUP,
                             0, 0, 0, 0, nullptr, nullptr, instance_, this)) return 1;
        taskbarCreated_ = RegisterWindowMessageW(L"TaskbarCreated");
        icon_.cbSize = sizeof(icon_);
        icon_.hWnd = owner_;
        icon_.uID = 1;
        icon_.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
        icon_.uCallbackMessage = trayMessage;
        icon_.hIcon = static_cast<HICON>(LoadImageW(instance_, MAKEINTRESOURCEW(101), IMAGE_ICON,
            GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), LR_SHARED));
        updateTray();
        if (!trayVisible_ || !SetTimer(owner_, heartbeat, 750, nullptr)) {
            error(nullptr, L"Не удалось добавить Lunarion в область уведомлений.");
            return 1;
        }
        WTSRegisterSessionNotification(owner_, NOTIFY_FOR_THIS_SESSION);
        power_ = RegisterPowerSettingNotification(owner_, &GUID_CONSOLE_DISPLAY_STATE, DEVICE_NOTIFY_WINDOW_HANDLE);
        if (input) select(input);
        else PostMessageW(owner_, chooseMessage, 0, 0);

        MSG msg{};
        while (GetMessageW(&msg, nullptr, 0, 0) > 0) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        return 0;
    }
};
}
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR, int) {
    using namespace lunarion;
    HANDLE guard = CreateMutexW(nullptr, FALSE, L"Local\\Lunarion.Core.SingleInstance");
    if (!guard) return 1;
    if (GetLastError() == ERROR_ALREADY_EXISTS) {
        if (HWND other = FindWindowW(controllerClass, nullptr))
            PostMessageW(other, chooseMessage, 0, 0);
        CloseHandle(guard);
        return 0;
    }
    int result = 1;
    const HRESULT com = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE);
    if (SUCCEEDED(com)) {
        const HRESULT mf = MFStartup(MF_VERSION);
        if (SUCCEEDED(mf)) {
            int count{};
            auto args = CommandLineToArgvW(GetCommandLineW(), &count);
            result = App(instance).run(args && count > 1 ? args[1] : nullptr);
            if (args) LocalFree(args);
            MFShutdown();
        } else error(nullptr, L"Нужны компоненты Media Foundation.", mf);
        CoUninitialize();
    }
    CloseHandle(guard);
    return result;
}
