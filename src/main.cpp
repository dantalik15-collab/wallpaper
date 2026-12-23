#include "desktop.h"
#include "diagnostics.h"
#include "player.h"
#include "playlist.h"
#include "picture.h"
#include "scene.h"
#include "web.h"
#include "policy.h"
#include "settings.h"

#include <shellapi.h>
#include <shlwapi.h>
#include <shobjidl.h>
#include <wtsapi32.h>
#include <powrprof.h>
#include <dbt.h>
#include <cwchar>
#include <cmath>
#include <string>
#include <utility>
#include <mferror.h>

namespace lunarion {
namespace {
constexpr UINT trayMessage = WM_APP + 1;
constexpr UINT chooseMessage = WM_APP + 3;
constexpr UINT stateMessage = WM_APP + 8;
constexpr UINT_PTR heartbeat = 1;
constexpr UINT_PTR reportTimer = 2;
constexpr UINT_PTR animationTimer = 3;
constexpr wchar_t controllerClass[] = L"Lunarion.Controller";
enum Command : UINT { choose = 1, pauseToggle, stop, exitApp, unloadToggle, startupToggle, report, library, stopPlaylist };

std::wstring libraryExe(bool editor = false) {
    std::wstring path(32768, L'\0');
    const auto count = GetModuleFileNameW(nullptr, path.data(), static_cast<DWORD>(path.size()));
    if (!count || count >= path.size()) return {};
    path.resize(count);
    return path.substr(0, path.find_last_of(L"\\") + 1) + (editor ? L"Lunarion.Editor.exe" : L"Lunarion.exe");
}

bool libraryWindow(HWND sender, bool apply) {
    DWORD pid{};
    if (!sender || !GetWindowThreadProcessId(sender, &pid)) return false;
    HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!process) return false;
    DWORD count = 32768;
    std::wstring path(count, L'\0');
    const bool ok = QueryFullProcessImageNameW(process, 0, path.data(), &count) != FALSE;
    CloseHandle(process);
    if (!ok) return false;
    path.resize(count);
    return !_wcsicmp(path.c_str(), libraryExe().c_str()) || (apply && !_wcsicmp(path.c_str(), libraryExe(true).c_str()));
}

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
    const COMDLG_FILTERSPEC filter{L"Обои", L"*.mp4;*.mov;*.m4v;*.wmv;*.webm;*.mkv;*.avi;*.png;*.jpg;*.jpeg;*.webp;*.gif;*.lunar;*.html;*.htm"};
    dialog->SetTitle(L"Lunarion — выбрать обои");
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

class App {
    HINSTANCE instance_;
    HWND owner_{};
    UINT taskbarCreated_{};
    NOTIFYICONDATAW icon_{};
    HPOWERNOTIFY power_{};
    Desktop desktop_;
    Player player_;
    WebPlayer web_;
    Picture picture_;
    std::unique_ptr<Scene> scene_;
    Look look_;
    HWND previewOwner_{};
    int calendarMinute_=-1;
    bool needsComposite() const {return isScene(path_) || !(look_==Look{});}
    // Reuse the GPU resources when changing a slider. Switch renderer only at
    // the boundary between an untouched media file and an adjusted variant.
    void changeLook(Look next) {
        if (next==look_) return;
        bool was=needsComposite();
        look_=std::move(next);
        if (fullscreen_.released || path_.empty()) return;
        if (was!=needsComposite()) {
            if (!was && !picture_.active()) resumeAt_=0;
            attach();
        } else if (scene_) {
            if (FAILED(scene_->configure(look_))) { attach(); return; }
            drawScene(true);
        }
    }
    using Clock = std::chrono::steady_clock;
    Clock::time_point lastFrame_{}, nextFrame_{};
    double sceneTime_{};
    ULONGLONG sceneFrames_{};
    float mouseX_{}, mouseY_{};
    HANDLE wake_{};

    void drawScene(bool force=false) {
        auto now = Clock::now();
        if (!paused_) sceneTime_ += std::chrono::duration<double>(now-lastFrame_).count();
        lastFrame_ = now;
        const float oldX=mouseX_, oldY=mouseY_;
        POINT cursor{};
        if (GetCursorPos(&cursor)) {
            const float smooth = 1.f - std::exp(-10.f / scene_->fps());
            mouseX_ += (2.f*cursor.x/GetSystemMetrics(SM_CXSCREEN)-1-mouseX_)*smooth;
            mouseY_ += (2.f*cursor.y/GetSystemMetrics(SM_CYSCREEN)-1-mouseY_)*smooth;
        }
        if (!force && sceneFrames_ && !scene_->timeVarying() && std::abs(oldX-mouseX_)<.0001f && std::abs(oldY-mouseY_)<.0001f) {
            // A still with parallax needs no presents while the pointer is at rest.
            nextFrame_=now+std::chrono::milliseconds(50);
            return;
        }
        auto frameResult=scene_->draw(sceneTime_,mouseX_,mouseY_);
        if (FAILED(frameResult)) {
            if (!isScene(path_) && !sceneFrames_) {
                look_={};
                previewOwner_=nullptr;
                attach();
                if (!quietStartup_) error(owner_,L"Не удалось применить эффекты. Восстановлен обычный режим.",frameResult);
                return;
            }
            clearSurface(); // Device or shell lost. The heartbeat reattaches.
            if (++retries_ >= 3) fail(L"Не удалось вывести сцену Direct3D.");
            return;
        }
        if (frameResult!=S_FALSE) ++sceneFrames_;
        retries_ = 0;
        const auto step = std::chrono::duration_cast<Clock::duration>(std::chrono::duration<double>(1.0/scene_->fps()));
        if (force) nextFrame_=now;
        nextFrame_ += step;
        if (nextFrame_ <= now) nextFrame_ = now + step;
    }

    // Wait on messages and a one-shot timer. No frame timer while paused or static.
    void pump() {
        MSG msg{};
        for (;;) {
            while (PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)) {
                if (msg.message == WM_QUIT) return;
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }
            DWORD count = 0;
            DWORD timeout = INFINITE;
            if (scene_ && ready_ && !paused_ && scene_->animated()) {
                auto now = Clock::now();
                if (now >= nextFrame_) {
                    drawScene();
                    continue;
                }
                const auto ns = std::chrono::duration_cast<std::chrono::nanoseconds>(nextFrame_-now).count();
                LARGE_INTEGER due{};
                due.QuadPart = -(ns/100+1);
                if (wake_ && SetWaitableTimer(wake_,&due,0,nullptr,nullptr,FALSE)) count = 1;
                else timeout = static_cast<DWORD>(ns/1000000+1);
            }
            MsgWaitForMultipleObjectsEx(count,&wake_,timeout,QS_ALLINPUT,MWMO_INPUTAVAILABLE);
        }
    }
    PauseState pause_;
    FullscreenPolicy fullscreen_;
    Diagnostics diagnostics_;
    UnloadReport unloadReport_;
    Settings settings_;
    Preferences prefs_;
    Playlist playlist_;

    void updateBattery() {
        SYSTEM_POWER_STATUS power{};
        pause_.battery = prefs_.pauseBattery && GetSystemPowerStatus(&power) && power.ACLineStatus == 0;
    }

    void reloadRules() {
        prefs_ = settings_.load();
        fullscreen_.enabled = prefs_.unloadFullscreen;
        fullscreen_.delayMs = 1000ULL * prefs_.delaySeconds;
        fullscreen_.releaseAt = 0;
        updateBattery();
    }
    std::wstring savedVideo_;
    bool quietStartup_{};
    double resumeAt_{};
    unsigned unloads_{};
    UINT interval_{};
    const wchar_t* trayStatus_{};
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
        if (fullscreen_.released) return L"Плеер выгружен";
        if (pause_.manual) return L"Пауза вручную";
        if (pause_.locked || pause_.suspended || pause_.displayOff) return L"Экран неактивен";
        if (pause_.battery) return L"Пауза — питание от батареи";
        if (pause_.fullscreen) return L"Пауза — активное приложение";
        return ready_ ? L"Воспроизведение" : L"Подготовка обоев";
    }

    void updateTray() {
        const auto current = status();
        if (!trayVisible_ || trayStatus_ != current) {
            trayStatus_ = current;
            swprintf_s(icon_.szTip, L"Lunarion · %ls", current);
            trayVisible_ = Shell_NotifyIconW(trayVisible_ ? NIM_MODIFY : NIM_ADD, &icon_) != FALSE;
        }

        // No periodic checks with no wallpaper. A paused frame only needs an
        // occasional shell health check. Session changes arrive as messages.
        const bool idle = pause_.manual || pause_.locked || pause_.displayOff || pause_.suspended;
        const UINT next = path_.empty() && trayVisible_ ? 0 : (ready_ && idle ? 5000 : 750);
        if (next != interval_) {
            if (next) {
                if (SetTimer(owner_, heartbeat, next, nullptr)) interval_ = next;
            } else {
                KillTimer(owner_, heartbeat);
                interval_ = 0;
            }
        }
    }

    void cancelReport() {
        KillTimer(owner_, reportTimer);
        diagnostics_.cancel();
    }

    void clearSurface() {
        cancelReport();
        ready_ = false;
        paused_ = true;
        fullscreen_.releaseAt = 0;
        deadline_ = 0;
        KillTimer(owner_, animationTimer);
        web_.close();
        scene_.reset();
        if (wake_) { CloseHandle(wake_); wake_ = nullptr; }
        picture_.close();
        player_.close();
        desktop_.detach();
    }

    void fail(const wchar_t* reason, HRESULT hr = S_OK) {
        clearSurface();
        failed_ = true;
        path_.clear();
        playlist_ = {};
        updateTray();
        if (!quietStartup_) error(owner_, reason, hr);
        quietStartup_ = false;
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
            cancelReport(); // Do not label a mixed interval as playback or pause.
            const bool requested = pause_.paused();
            HRESULT hr = S_OK;
            if (web_.active()) web_.pause(requested);
            else if (scene_) {
                lastFrame_ = nextFrame_ = Clock::now();
                scene_->listen(!requested);
                if (requested && wake_) CancelWaitableTimer(wake_);
            } else if (picture_.active()) {
                KillTimer(owner_, animationTimer);
                if (!requested && picture_.delay()) SetTimer(owner_, animationTimer, picture_.delay(), nullptr);
            } else hr = player_.pause(requested);
            if (FAILED(hr)) {
                playbackFailure(L"Не удалось изменить состояние плеера.", {0, 0, hr});
                return;
            }
            paused_ = requested;
        }
        updateTray();
    }

    void load(bool gpu) {
        cancelReport();
        ready_ = false;
        paused_ = true;
        fullscreen_.releaseAt = 0;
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
        if (path_.empty() || fullscreen_.released) return;
        clearSurface();
        updateTray();
        if (!desktop_.attach(instance_)) {
            if (++retries_ >= (quietStartup_ ? 40u : 10u))
                fail(L"Проводник не предоставил поверхность рабочего стола. Попробуйте выбрать файл ещё раз.");
            return;
        }
        SetWindowLongPtrW(desktop_.window(), GWLP_USERDATA, reinterpret_cast<LONG_PTR>(this));
        if (isWeb(path_)) {
            if (!web_.open(desktop_.window(),path_)) {
                fail(L"Не удалось запустить Lunarion.Web.exe. Распакуйте сборку целиком.");
                return;
            }
            ShowWindow(desktop_.window(), SW_SHOWNOACTIVATE);
        } else if (needsComposite()) {
            auto next = std::make_unique<Scene>();
            auto hr = next->openSource(desktop_.window(),path_);
            if (SUCCEEDED(hr)) hr=next->configure(look_);
            if (FAILED(hr) && !isScene(path_)) {
                next.reset();
                look_={};
                previewOwner_=nullptr;
                attach();
                if (!quietStartup_) error(owner_,L"Для файла недоступны эффекты. Восстановлен обычный режим.",hr);
                return;
            }
            if (FAILED(hr)) {
                fail(L"Не удалось открыть сцену. Проверьте файл .lunar и поддержку Direct3D 11.",hr);
                return;
            }
            scene_ = std::move(next);
            wake_ = CreateWaitableTimerExW(nullptr,nullptr,0x2 /* high resolution */,TIMER_ALL_ACCESS);
            sceneTime_ = resumeAt_;
            resumeAt_ = 0;
            sceneFrames_ = 0;
            mouseX_ = mouseY_ = 0;
            lastFrame_ = nextFrame_ = Clock::now();
            markReady();
            drawScene();
        } else if (isPicture(path_)) {
            const auto hr = picture_.open(path_);
            if (FAILED(hr)) {
                fail(L"Не удалось открыть изображение. Для WebP может потребоваться расширение Windows.", hr);
                return;
            }
            markReady();
            InvalidateRect(desktop_.window(), nullptr, FALSE);
        } else load(true);
    }

    void select(const std::wstring& input, bool restoring = false, bool cycling = false) {
        auto path = resolveVideo(input);
        if (path.empty()) {
            if (!restoring) error(owner_, L"Выберите доступный файл обоев.");
            else if (!quietStartup_) return;
            else {
                failed_ = true;
                quietStartup_ = false;
                updateTray();
            }
            return;
        }
        if (!cycling) playlist_ = {};
        failed_ = false;
        retries_ = 0;
        pause_.manual = false;
        fullscreen_.reset();
        unloads_ = 0;
        unloadReport_ = {};
        resumeAt_ = 0;
        path_ = std::move(path);
        previewOwner_=nullptr;
        look_=loadLook(path_);
        attach();
    }

    void rememberVideo() {
        if (path_ == savedVideo_) return;
        const auto result = settings_.saveVideo(path_);
        if (result == ERROR_SUCCESS) savedVideo_ = path_;
        else error(owner_, path_.empty() ? L"Не удалось удалить сохранённый путь к обоям."
                                         : L"Не удалось запомнить выбранные обои.",
                   HRESULT_FROM_WIN32(result));
    }

    void browse() {
        if (picking_) return;
        quietStartup_ = false;
        picking_ = true;
        std::wstring file;
        const HRESULT hr = pickVideo(owner_, file);
        if (SUCCEEDED(hr)) select(std::move(file));
        else if (hr != HRESULT_FROM_WIN32(ERROR_CANCELLED))
            error(owner_, L"Не удалось открыть окно выбора файла.", hr);
        picking_ = false;
    }

    void startReport() {
        if (!ready_ || diagnostics_.active()) return;
        if (web_.active()) {
            MessageBoxW(owner_,L"HTML · Microsoft Edge WebView2\nЗагрузка зависит от страницы. Учитывайте Lunarion.Web.exe и его дочерние процессы в Диспетчере задач.",L"Lunarion",MB_OK|MB_ICONINFORMATION);
            return;
        }
        diagnostics_.start(player_,scene_ ? &sceneFrames_ : nullptr);
        if (!SetTimer(owner_, reportTimer, 3000, nullptr)) {
            diagnostics_.cancel();
            error(owner_, L"Не удалось запустить замер.");
        }
    }

    void showReport() {
        KillTimer(owner_, reportTimer);
        if (!ready_ || !diagnostics_.active()) return;
        const auto numbers = diagnostics_.finish(player_,scene_ ? &sceneFrames_ : nullptr);
        const auto mode = scene_ ? L"Direct3D 11" : picture_.active() ? L"GDI+" : player_.gpuRequested() ? L"Direct3D 11 / DXGI" : L"Выбор Windows";
        const auto message = (scene_ ? scene_->info() : picture_.active() ? picture_.info() : videoInfo(path_.c_str())) + L"\n" + status() + L" · " + mode +
            L"\n\n" + numbers + L"\nВыгрузок с момента выбора видео — " +
            std::to_wstring(unloads_) + unloadReport_.summary() + L"\n\nCtrl+C — скопировать отчёт";
        MessageBoxW(owner_, message.c_str(), L"Lunarion 0.6.0 · Диагностика", MB_OK | MB_ICONINFORMATION);
    }

    void showLibrary() {
        const auto exe = libraryExe();
        if (exe.empty() || GetFileAttributesW(exe.c_str()) == INVALID_FILE_ATTRIBUTES) {
            browse(); // Standalone Core builds still work without the UI.
            return;
        }
        if (reinterpret_cast<INT_PTR>(ShellExecuteW(owner_, L"open", exe.c_str(), nullptr, nullptr, SW_SHOW)) <= 32)
            error(owner_, L"Не удалось открыть библиотеку. Проверьте файлы Lunarion.");
    }

    void menu() {
        if (picking_) return;
        const HMENU popup = CreatePopupMenu();
        if (!popup) return;
        const UINT disabled = path_.empty() ? MF_GRAYED : MF_ENABLED;
        AppendMenuW(popup, MF_GRAYED, 0, status());
        AppendMenuW(popup, MF_SEPARATOR, 0, nullptr);
        AppendMenuW(popup, MF_STRING, library, L"Открыть библиотеку");
        AppendMenuW(popup, MF_STRING, choose, L"Выбрать обои…");
        AppendMenuW(popup, MF_STRING | disabled, pauseToggle,
                    pause_.manual ? L"Снять ручную паузу" : L"Пауза вручную");
        AppendMenuW(popup, MF_STRING | (fullscreen_.enabled ? MF_CHECKED : MF_UNCHECKED),
                    unloadToggle, (L"Выгружать плеер через " + std::to_wstring(prefs_.delaySeconds) + L" с автопаузы окна").c_str());
        if (playlist_.active()) AppendMenuW(popup, MF_STRING, stopPlaylist, L"Остановить плейлист");
        const auto startup = settings_.startup();
        AppendMenuW(popup, MF_STRING | (startup == Startup::off ? MF_UNCHECKED : MF_CHECKED),
                    startupToggle, startup == Startup::other ? L"Автозапуск другой копии Lunarion (отключить)"
                                                             : L"Запускать при входе в Windows");
        AppendMenuW(popup, MF_STRING | (ready_ && !diagnostics_.active() ? MF_ENABLED : MF_GRAYED),
                    report, diagnostics_.active() ? L"Идёт замер…" : L"Диагностика за 3 секунды");
        AppendMenuW(popup, MF_STRING | (savedVideo_.empty() ? disabled : MF_ENABLED), stop, L"Вернуть фон Windows");
        AppendMenuW(popup, MF_SEPARATOR, 0, nullptr);
        AppendMenuW(popup, MF_STRING, exitApp, L"Выйти из Lunarion");
        POINT position{};
        GetCursorPos(&position);
        SetForegroundWindow(owner_);
        const auto command = TrackPopupMenu(popup, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY,
                                             position.x, position.y, 0, owner_, nullptr);
        DestroyMenu(popup);
        PostMessageW(owner_, WM_NULL, 0, 0);
        execute(command);
    }

    void execute(UINT command) {
        switch (command) {
        case library: showLibrary(); break;
        case choose: browse(); break;
        case pauseToggle:
            pause_.manual = !pause_.manual;
            tick();
            break;
        case unloadToggle: {
            const auto result = settings_.saveUnload(!fullscreen_.enabled);
            if (result != ERROR_SUCCESS) {
                error(owner_, L"Не удалось сохранить настройку выгрузки.", HRESULT_FROM_WIN32(result));
                break;
            }
            fullscreen_.enabled = !fullscreen_.enabled;
            tick();
            break;
        }
        case startupToggle: {
            const auto startup = settings_.startup();
            const auto result = settings_.setStartup(startup == Startup::off);
            if (result != ERROR_SUCCESS)
                error(owner_, result == ERROR_FILENAME_EXCED_RANGE
                    ? L"Путь для автозапуска слишком длинный. Переместите Lunarion в папку с коротким путём."
                    : L"Не удалось изменить настройку автозапуска.", HRESULT_FROM_WIN32(result));
            break;
        }
        case report: startReport(); break;
        case stopPlaylist: playlist_ = {}; break;
        case stop:
            playlist_ = {};
            path_.clear();
            previewOwner_=nullptr; look_={};
            quietStartup_ = false;
            failed_ = false;
            pause_.manual = false;
            fullscreen_.reset();
            clearSurface();
            updateTray();
            rememberVideo();
            break;
        case exitApp: PostQuitMessage(0); break;
        }
    }

    void markReady() {
        deadline_ = 0;
        if (!scene_) retries_ = 0;
        ready_ = true;
        if (resumeAt_ > 0 && std::isfinite(resumeAt_)) {
            // A driver can reject a seek. In that case, play from the start.
            player_.seek(resumeAt_);
        }
        resumeAt_ = 0;
        fullscreen_.update(pause_, foregroundOnPrimary(prefs_), GetTickCount64());
        ShowWindow(desktop_.window(), SW_SHOWNOACTIVATE);
        syncPlayback();
        if (ready_) {
            quietStartup_ = false;
            settings_.record(path_);
            rememberVideo();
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
            if (!ready_) markReady();
        } else {
            const auto detail = player_.details(notice);
            playbackFailure(mediaReason(detail), detail);
        }
    }

    void tick() {
        if (previewOwner_ && !IsWindow(previewOwner_)) {
            previewOwner_=nullptr;
            changeLook(loadLook(path_));
        }
        if (scene_ && ready_ && !paused_ && scene_->calendar() && !scene_->timeVarying()) {
            SYSTEMTIME st{};
            GetLocalTime(&st);
            if (calendarMinute_!=st.wMinute) { calendarMinute_=st.wMinute; drawScene(true); }
        }
        if (!path_.empty()) {
            const auto now = GetTickCount64();
            const bool inactive = pause_.suspended || pause_.displayOff || pause_.locked;
            const auto foreground = inactive || pause_.manual ? Foreground::normal : foregroundOnPrimary(prefs_);
            // While loading, do not start an unload countdown. The ready event
            // rechecks the foreground before starting the first frame.
            if (ready_ || fullscreen_.released) {
                const auto action = fullscreen_.update(pause_, foreground, now);
                if (action == Transition::release) {
                    ++unloads_;
                    resumeAt_ = web_.active() ? 0 : scene_ ? sceneTime_ : player_.position();
                    const auto before = memorySnapshot();
                    clearSurface();
                    unloadReport_.begin(before, GetTickCount64());
                } else if (fullscreen_.released || action == Transition::restore) {
                    unloadReport_.sample(now, action == Transition::restore);
                }
            }
            if (!fullscreen_.released) {
                if (!desktop_.valid()) attach();
                else if (web_.active()) {
                    int state=web_.poll();
                    if (state<0) {
                        fail(state==-2 ? L"Веб-обои не ответили вовремя и были остановлены." :
                            L"Не удалось открыть HTML. Проверьте файлы обоев и установку Microsoft Edge WebView2 Runtime.");
                        return;
                    }
                    if (!ready_ && state==1) markReady();
                }
                else if (deadline_ && now >= deadline_) {
                    playbackFailure(L"Истекло время ожидания видео.", {0, 0, HRESULT_FROM_WIN32(ERROR_TIMEOUT)});
                }
            }
        }
        syncPlayback();
        if (ready_ && playlist_.active()) {
            auto file = playlist_.next(GetTickCount64(), pause_.paused());
            if (!file.empty()) select(file, false, true);
        }
    }

    // Read-only state query and a bounded set of UI actions. All mutations
    // use the same window thread and handlers as the tray.
    LRESULT libraryAction(HWND sender, const COPYDATASTRUCT* data) {
        if (!data || picking_ || !libraryWindow(sender, data->dwData == 1)) return FALSE;
        if (data->dwData==10 || data->dwData==11) {
            if (isWeb(path_) || !data->lpData || data->cbData>1048576 || path_.empty()) return FALSE;
            Reader reader{Bytes(static_cast<const BYTE*>(data->lpData),data->cbData)};
            if (reader.number()!=static_cast<int>(path_.size())) return FALSE;
            auto bytes=reader.take(path_.size()*2);
            if (!reader.valid || std::memcmp(bytes.data(),path_.data(),bytes.size())) return FALSE;
            Look next;
            if (data->dwData==10) {
                if (!next.parse(reader.rest)) return FALSE;
                previewOwner_=sender;
            } else {
                if (!reader.rest.empty()) return FALSE;
                previewOwner_=nullptr;
                next=loadLook(path_);
            }
            ReplyMessage(TRUE);
            changeLook(std::move(next));
            return TRUE;
        }
        if (data->dwData == 8) {
            if (!data->lpData || !data->cbData || data->cbData > 524288 || data->cbData % sizeof(wchar_t))
                return FALSE;
            if (!playlist_.parse(std::wstring(static_cast<const wchar_t*>(data->lpData), data->cbData / sizeof(wchar_t))))
                return FALSE;
            ReplyMessage(TRUE);
            select(playlist_.files.front(), false, true);
            return TRUE;
        }
        if (data->dwData == 1) {
            if (!data->lpData || data->cbData < 2 || data->cbData > 65536 ||
                data->cbData % sizeof(wchar_t)) return FALSE;
            std::wstring file(static_cast<const wchar_t*>(data->lpData), data->cbData / sizeof(wchar_t));
            if (file.find(L'\0') != std::wstring::npos || file.size() < 4 ||
                file[1] != L':' || file[2] != L'\\' || PathIsUNCW(file.c_str()) ||
                resolveVideo(file).empty()) return FALSE;
            ReplyMessage(TRUE);
            select(file);
            return TRUE;
        }
        if (data->cbData != 0) return FALSE;
        UINT command{};
        switch (data->dwData) {
        case 2: if (path_.empty()) return FALSE;
                command = pauseToggle; break;
        case 3: command = stop; break;
        case 4: command = unloadToggle; break;
        case 5: command = startupToggle; break;
        case 6: if (!ready_ || diagnostics_.active()) return FALSE;
                command = report; break;
        case 7: reloadRules(); ReplyMessage(TRUE); tick(); return TRUE;
        case 9: command = stopPlaylist; break;
        default: return FALSE;
        }
        ReplyMessage(TRUE);
        execute(command);
        return TRUE;
    }

    LRESULT handle(UINT msg, WPARAM w, LPARAM l) {
        if (taskbarCreated_ && msg == taskbarCreated_) {
            trayVisible_ = false;
            updateTray();
            if (!desktop_.valid()) attach();
            return 0;
        }
        switch (msg) {
        case chooseMessage: showLibrary(); return 0;
        case stateMessage:
            return 0x200 | (playlist_.active() ? 1024 : 0) | (pause_.battery ? 2048 : 0) | (!path_.empty() ? 1 : 0) | (ready_ ? 2 : 0) |
                   (pause_.manual ? 4 : 0) | (pause_.paused() ? 8 : 0) |
                   (fullscreen_.released ? 16 : 0) | (fullscreen_.enabled ? 32 : 0) |
                   (failed_ ? 64 : 0) | (diagnostics_.active() ? 128 : 0);
        case WM_COPYDATA:
            return libraryAction(reinterpret_cast<HWND>(w), reinterpret_cast<const COPYDATASTRUCT*>(l));
        case trayMessage:
            if (l == WM_LBUTTONUP) showLibrary();
            if (l == WM_RBUTTONUP) menu();
            return 0;
        case mediaMessage:
            if (player_.current(w)) mediaEvent(MediaEvent::unpack(l));
            return 0;
        case WM_DISPLAYCHANGE:
            clearSurface(); // reattach with the new primary display geometry on the next tick
            return 0;
        case WM_TIMER:
            if (w == heartbeat) tick();
            if (w == reportTimer) showReport();
            if (w == animationTimer && ready_ && !paused_ && picture_.delay() && desktop_.valid()) {
                picture_.advance();
                InvalidateRect(desktop_.window(), nullptr, FALSE);
                SetTimer(owner_, animationTimer, picture_.delay(), nullptr);
            }
            return 0;
        case WM_WTSSESSION_CHANGE:
            if (w == WTS_SESSION_LOCK || w == WTS_SESSION_UNLOCK) {
                pause_.locked = w == WTS_SESSION_LOCK;
                tick();
            }
            return 0;
        case WM_POWERBROADCAST:
            updateBattery();
            if (w == PBT_APMSUSPEND) pause_.suspended = true;
            if (w == PBT_APMRESUMEAUTOMATIC || w == PBT_APMRESUMESUSPEND) pause_.suspended = false;
            if (w == PBT_POWERSETTINGCHANGE && l) {
                auto setting = reinterpret_cast<const POWERBROADCAST_SETTING*>(l);
                if (setting->PowerSetting == GUID_CONSOLE_DISPLAY_STATE && setting->DataLength == sizeof(DWORD))
                    pause_.displayOff = setting->Data[0] == 0;
            }
            tick();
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
            const auto dc = BeginPaint(window, &paint);
            auto app = reinterpret_cast<App*>(GetWindowLongPtrW(window, GWLP_USERDATA));
            if (app && app->ready_ && app->picture_.active()) {
                RECT bounds{};
                GetClientRect(window, &bounds);
                app->picture_.draw(dc, bounds);
            }
            EndPaint(window, &paint);
            if (app && app->ready_ && !app->web_.active() && !app->scene_ && !app->picture_.active()) app->player_.repaint();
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

    int run(const wchar_t* input, bool atLogin) {
        reloadRules();
        savedVideo_ = std::move(prefs_.lastVideo);
        quietStartup_ = atLogin;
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
        interval_ = SetTimer(owner_, heartbeat, 750, nullptr) ? 750 : 0;
        if (!interval_) {
            error(nullptr, L"Не удалось запустить таймер состояния.");
            return 1;
        }
        updateTray();
        if (!trayVisible_ && !atLogin) {
            error(nullptr, L"Не удалось добавить Lunarion в область уведомлений.");
            return 1;
        }
        WTSRegisterSessionNotification(owner_, NOTIFY_FOR_THIS_SESSION);
        power_ = RegisterPowerSettingNotification(owner_, &GUID_CONSOLE_DISPLAY_STATE, DEVICE_NOTIFY_WINDOW_HANDLE);
        if (input) select(input);
        else if (!savedVideo_.empty()) select(savedVideo_, true);
        if (!input && !atLogin) PostMessageW(owner_, chooseMessage, 0, 0);

        pump();
        return 0;
    }
};
}
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR, int) {
    using namespace lunarion;
    int count{};
    auto args = CommandLineToArgvW(GetCommandLineW(), &count);
    const std::wstring argument = args && count > 1 ? args[1] : L"";
    if (args) LocalFree(args);
    const bool atLogin = argument == startupFlag;
    HANDLE guard = CreateMutexW(nullptr, FALSE, L"Local\\Lunarion.Core.SingleInstance");
    if (!guard) return 1;
    if (GetLastError() == ERROR_ALREADY_EXISTS) {
        if (!atLogin) {
            if (HWND other = FindWindowW(controllerClass, nullptr))
                PostMessageW(other, chooseMessage, 0, 0);
        }
        CloseHandle(guard);
        return 0;
    }
    int result = 1;
    const HRESULT com = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE);
    if (SUCCEEDED(com)) {
        const HRESULT mf = MFStartup(MF_VERSION);
        if (SUCCEEDED(mf)) {
            result = App(instance).run(atLogin || argument.empty() ? nullptr : argument.c_str(), atLogin);
            MFShutdown();
        } else if (!atLogin) error(nullptr, L"Нужны компоненты Media Foundation.", mf);
        CoUninitialize();
    }
    CloseHandle(guard);
    return result;
}
