#pragma once
#include "settings.h"
#include <vector>
#include <cwchar>

namespace lunarion {
// The UI sends a snapshot. The native player keeps cycling without a UI process.
struct Playlist {
    std::vector<std::wstring> files;
    size_t index{};
    ULONGLONG duration{}, due{};

    bool active() const { return !files.empty(); }
    bool parse(const std::wstring& text) {
        if (text.size() > 262144 || text.find_first_of(L"\r") != std::wstring::npos ||
            text.find(L'\0') != std::wstring::npos) return false;
        wchar_t* end{};
        auto seconds = std::wcstoul(text.c_str(), &end, 10);
        if (seconds < 10 || seconds > 86400 || *end != L'\n') return false;
        Playlist list;
        list.duration = seconds * 1000ULL;
        auto start = static_cast<size_t>(end - text.c_str()) + 1;
        while (start < text.size()) {
            const auto cut = text.find(L'\n', start);
            auto item = text.substr(start, cut - start);
            if (item.size() < 4 || item[1] != L':' || item[2] != L'\\') return false;
            if (auto file = resolveVideo(item); !file.empty()) list.files.push_back(std::move(file));
            if (cut == std::wstring::npos) break;
            start = cut + 1;
        }
        if (list.files.size() < 2) return false;
        *this = std::move(list);
        return true;
    }

    std::wstring next(ULONGLONG now, bool paused) {
        if (!active()) return {};
        if (!due) due = now + duration;
        if (paused || now < due) return {};
        due = 0;
        for (size_t i = 1; i < files.size(); ++i) {
            const auto at = (index + i) % files.size();
            if (auto file = resolveVideo(files[at]); !file.empty()) {
                index = at;
                return file;
            }
        }
        return {};
    }
};
}
