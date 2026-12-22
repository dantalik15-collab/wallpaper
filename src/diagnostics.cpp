#include "diagnostics.h"
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <wrl/client.h>
#include <psapi.h>
#include <pdhmsg.h>
#include <cwchar>
#include <vector>

namespace lunarion {
namespace {
std::wstring number(double value, int precision = 1) {
    wchar_t buf[48]{};
    swprintf_s(buf, L"%.*f", precision, value);
    return buf;
}

ULONGLONG cpuTime() {
    FILETIME create{}, exit{}, kernel{}, user{};
    if (!GetProcessTimes(GetCurrentProcess(), &create, &exit, &kernel, &user)) return 0;
    auto ticks = [](FILETIME t) { return (ULONGLONG(t.dwHighDateTime) << 32) | t.dwLowDateTime; };
    return ticks(kernel) + ticks(user);
}

std::wstring memoryText(const MemorySample& data) {
    if (!data.workingSet) return L"Память — нет данных\n";
    auto mib = [](SIZE_T bytes) { return number(bytes / 1048576.0) + L" МиБ\n"; };
    std::wstring text = L"Память перед запуском счётчиков GPU\n";
    if (data.privateWorkingSet)
        text += L"Частный рабочий набор — " + mib(*data.privateWorkingSet);
    text += L"Весь рабочий набор — " + mib(data.workingSet);
    text += L"Частная выделенная память — " + mib(data.privateCommit);
    return text;
}

std::wstring frameDelta(std::optional<ULONGLONG> first, std::optional<ULONGLONG> last,
                        double seconds = 0) {
    if (!first || !last) return L"нет данных";
    if (*last < *first) return L"счётчик сброшен";
    const auto count = *last - *first;
    auto text = std::to_wstring(count);
    if (seconds > 0) text += L" (" + number(static_cast<double>(count) / seconds) + L" кадр/с)";
    return text;
}

// Look only at this process. Windows may expose multiple VideoDecode engines.
// Report the busiest engine rather than summing percentages across adapters.
std::wstring videoDecode(PDH_HCOUNTER counter) {
    DWORD size{}, count{};
    if (counter && PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, &size, &count, nullptr) == static_cast<PDH_STATUS>(PDH_MORE_DATA)) {
        using Item = PDH_FMT_COUNTERVALUE_ITEM_W;
        std::vector<Item> items((size + sizeof(Item) - 1) / sizeof(Item));
        if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, &size, &count, items.data()) == ERROR_SUCCESS) {
            const auto prefix = L"pid_" + std::to_wstring(GetCurrentProcessId()) + L"_";
            double peak = -1;
            for (DWORD i = 0; i < count; ++i) {
                const auto& item = items[i];
                if (!item.szName || std::wcsncmp(item.szName, prefix.c_str(), prefix.size()) ||
                    !std::wcsstr(item.szName, L"engtype_VideoDecode")) continue;
                const auto& value = item.FmtValue;
                if ((value.CStatus == PDH_CSTATUS_VALID_DATA || value.CStatus == PDH_CSTATUS_NEW_DATA)
                    && value.doubleValue > peak) peak = value.doubleValue;
            }
            if (peak >= 0) return number(peak) + L" %";
        }
    }
    return L"нет данных";
}
}

MemorySample memorySnapshot() {
    // PROCESS_MEMORY_COUNTERS_EX2 layout for SDKs that only declare EX.
    // Older systems may reject the larger size or fill only the EX prefix.
    struct ExtendedCounters {
        PROCESS_MEMORY_COUNTERS_EX base{};
        SIZE_T privateWorkingSet{SIZE_MAX};
        ULONG64 sharedCommit{};
    } data;
    auto read = [&](DWORD size) {
        data.base.cb = size;
        return GetProcessMemoryInfo(GetCurrentProcess(),
            reinterpret_cast<PROCESS_MEMORY_COUNTERS*>(&data), size);
    };
    const bool extended = read(sizeof(data)) && data.base.cb == sizeof(data);
    if (!extended && !read(sizeof(data.base))) return {};
    MemorySample result{data.base.WorkingSetSize, data.base.PrivateUsage, std::nullopt};
    if (extended && data.privateWorkingSet <= data.base.WorkingSetSize)
        result.privateWorkingSet = data.privateWorkingSet;
    return result;
}

void UnloadReport::begin(MemorySample before, ULONGLONG now) {
    before_ = before;
    start_ = now;
    pending_ = true;
    complete_ = false;
}

void UnloadReport::sample(ULONGLONG now, bool restoring) {
    // Give the driver time to release buffers. Always sample before reopening.
    if (!pending_ || (!restoring && now - start_ < 2000)) return;
    delay_ = now - start_;
    after_ = memorySnapshot();
    pending_ = false;
    complete_ = true;
}

std::wstring UnloadReport::summary() const {
    if (!complete_) return {};
    auto text = L"\nПамять до выгрузки и спустя " +
        number(static_cast<double>(delay_) / 1000.0, 2) + L" с\n";
    if (!before_.workingSet || !after_.workingSet) return text + L"Память — нет данных";
    auto change = [](SIZE_T first, SIZE_T last) {
        return number(first / 1048576.0) + L" → " + number(last / 1048576.0) + L" МиБ";
    };
    if (before_.privateWorkingSet && after_.privateWorkingSet)
        text += L"Частный рабочий набор — " +
            change(*before_.privateWorkingSet, *after_.privateWorkingSet) + L"\n";
    return text + L"Весь рабочий набор — " + change(before_.workingSet, after_.workingSet);
}

// Read native stream metadata only on demand. No ReadSample or second playback.
std::wstring videoInfo(const wchar_t* path) {
    using Microsoft::WRL::ComPtr;
    ComPtr<IMFSourceReader> reader;
    ComPtr<IMFMediaType> type;
    if (FAILED(MFCreateSourceReaderFromURL(path, nullptr, &reader)) ||
        FAILED(reader->GetNativeMediaType(static_cast<DWORD>(MF_SOURCE_READER_FIRST_VIDEO_STREAM), 0, &type)))
        return L"Сведения о видео недоступны";
    GUID subtype{};
    type->GetGUID(MF_MT_SUBTYPE, &subtype);
    const auto ext = std::wcsrchr(path,L'.');
    std::wstring text = ext ? ext + 1 : L"Видео";
    CharUpperBuffW(text.data(), static_cast<DWORD>(text.size()));
    if (subtype == MFVideoFormat_H264) text += L" · H.264";
    else if (subtype == MFVideoFormat_HEVC) text += L" · HEVC";
    else if (subtype == MFVideoFormat_VP90) text += L" · VP9";
    else if (subtype == MFVideoFormat_AV1) text += L" · AV1";
    UINT32 w{}, h{}, num{}, den{};
    if (SUCCEEDED(MFGetAttributeSize(type.Get(), MF_MT_FRAME_SIZE, &w, &h)))
        text += L" · " + std::to_wstring(w) + L" × " + std::to_wstring(h);
    if (SUCCEEDED(MFGetAttributeRatio(type.Get(), MF_MT_FRAME_RATE, &num, &den)) && den)
        text += L" · " + number(double(num) / den, 2) + L" кадр/с";
    return text;
}

void Diagnostics::start(const Player& player, const ULONGLONG* sceneFrames) {
    cancel();
    memory_ = memoryText(memorySnapshot());
    const auto setupStart = Clock::now();
    if (PdhOpenQueryW(nullptr, 0, &query_) == ERROR_SUCCESS) {
        if (PdhAddEnglishCounterW(query_, L"\\GPU Engine(*)\\Utilization Percentage", 0, &decode_) ||
            PdhCollectQueryData(query_)) {
            cancel();
        }
    }
    // PDH can take hundreds of milliseconds on first use. Exclude that
    // time from both the frame delta and the clock used to calculate FPS.
    setupMs_ = std::chrono::duration<double, std::milli>(Clock::now() - setupStart).count();
    cpuStart_ = cpuTime();
    framesStart_ = sceneFrames ? FrameStats{*sceneFrames, std::nullopt} : player.frameStats();
    start_ = Clock::now();
    measuring_ = true;
}

std::wstring Diagnostics::finish(const Player& player, const ULONGLONG* sceneFrames) {
    const auto frames = sceneFrames ? FrameStats{*sceneFrames, std::nullopt} : player.frameStats();
    const double elapsed = std::chrono::duration<double>(Clock::now() - start_).count();
    const auto cpu = cpuTime();
    const auto threads = GetActiveProcessorCount(ALL_PROCESSOR_GROUPS);
    std::wstring text = L"Процесс Lunarion.Core.exe за " + number(elapsed, 2) + L" с\n";
    if (threads && elapsed > 0 && cpu >= cpuStart_)
        text += L"Средняя загрузка ЦП — " + number(static_cast<double>(cpu - cpuStart_) / (100000.0 * elapsed * threads), 2) + L" %\n";
    if (query_ && PdhCollectQueryData(query_)) decode_ = nullptr;
    text += L"GPU Video Decode — " + videoDecode(decode_) + L"\n";
    cancel();
    DEVMODEW screen{};
    screen.dmSize = sizeof(screen);
    if (EnumDisplaySettingsW(nullptr, ENUM_CURRENT_SETTINGS, &screen) && screen.dmDisplayFrequency > 1)
        text += L"Основной экран — " + std::to_wstring(screen.dmDisplayFrequency) + L" Гц\n";
    text += L"Выведено кадров — " + frameDelta(framesStart_.rendered, frames.rendered, elapsed) + L"\n";
    text += L"Пропущено кадров — " + frameDelta(framesStart_.dropped, frames.dropped) + L"\n";
    text += L"Подготовка счётчиков GPU вне замера — " + number(setupMs_, 0) + L" мс\n\n";
    text += memory_;
    return text;
}

void Diagnostics::cancel() {
    if (query_) PdhCloseQuery(query_);
    query_ = nullptr;
    decode_ = nullptr;
    measuring_ = false;
}
}
