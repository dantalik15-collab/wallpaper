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

// Read native stream metadata only on demand. No ReadSample or second playback.
std::wstring videoInfo(const wchar_t* path) {
    using Microsoft::WRL::ComPtr;
    ComPtr<IMFSourceReader> reader;
    ComPtr<IMFMediaType> type;
    if (FAILED(MFCreateSourceReaderFromURL(path, nullptr, &reader)) ||
        FAILED(reader->GetNativeMediaType(MF_SOURCE_READER_FIRST_VIDEO_STREAM, 0, &type)))
        return L"Сведения о видео недоступны";
    GUID subtype{};
    type->GetGUID(MF_MT_SUBTYPE, &subtype);
    std::wstring text = L"MP4";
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

void Diagnostics::start(ULONG frames) {
    cancel();
    if (PdhOpenQueryW(nullptr, 0, &query_) == ERROR_SUCCESS) {
        if (PdhAddEnglishCounterW(query_, L"\\GPU Engine(*)\\Utilization Percentage", 0, &decode_) ||
            PdhCollectQueryData(query_)) {
            cancel();
        }
    }
    framesStart_ = frames;
    cpuStart_ = cpuTime();
    startMs_ = GetTickCount64();
    measuring_ = true;
}

std::wstring Diagnostics::finish(ULONG frames) {
    const auto elapsed = GetTickCount64() - startMs_;
    const auto cpu = cpuTime();
    const auto threads = GetActiveProcessorCount(ALL_PROCESSOR_GROUPS);
    std::wstring text = L"Процесс Lunarion.Core.exe за " + number(elapsed / 1000.0) + L" с\n";
    if (threads && elapsed && cpu >= cpuStart_)
        text += L"Средняя загрузка ЦП — " + number((cpu - cpuStart_) / (100.0 * elapsed * threads), 2) + L" %\n";
    if (query_ && PdhCollectQueryData(query_)) decode_ = nullptr;
    text += L"GPU Video Decode — " + videoDecode(decode_) + L"\n";
    cancel();
    PROCESS_MEMORY_COUNTERS_EX memory{};
    memory.cb = sizeof(memory);
    if (GetProcessMemoryInfo(GetCurrentProcess(), reinterpret_cast<PROCESS_MEMORY_COUNTERS*>(&memory), sizeof(memory))) {
        text += L"Рабочий набор — " + number(memory.WorkingSetSize / 1048576.0) + L" МиБ\n";
        text += L"Частная выделенная память — " + number(memory.PrivateUsage / 1048576.0) + L" МиБ\n";
    }
    DEVMODEW screen{};
    screen.dmSize = sizeof(screen);
    if (EnumDisplaySettingsW(nullptr, ENUM_CURRENT_SETTINGS, &screen) && screen.dmDisplayFrequency > 1)
        text += L"Основной экран — " + std::to_wstring(screen.dmDisplayFrequency) + L" Гц\n";
    if (frames >= framesStart_ && elapsed)
        text += L"Выведено кадров — " + std::to_wstring(frames - framesStart_) + L" (" +
                number((frames - framesStart_) * 1000.0 / elapsed) + L" кадр/с)";
    else text += L"Счётчик кадров сброшен";
    return text;
}

void Diagnostics::cancel() {
    if (query_) PdhCloseQuery(query_);
    query_ = nullptr;
    decode_ = nullptr;
    measuring_ = false;
}
}
