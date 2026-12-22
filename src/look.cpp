#include "look.h"
#include <windows.h>
#include <filesystem>
#include <fstream>

namespace lunarion {
Look loadLook(const std::wstring& file) try {
    wchar_t folder[32768]{};
    DWORD n=GetEnvironmentVariableW(L"LOCALAPPDATA",folder,32768);
    if (!n || n>=32768) return {};
    uint64_t hash=14695981039346656037ull;
    for (wchar_t ch:file) hash=(hash^ch)*1099511628211ull;
    wchar_t name[32]{};
    swprintf_s(name,L"%016llx.bin",static_cast<unsigned long long>(hash));
    auto path=std::filesystem::path(folder)/L"Lunarion"/L"Variants"/name;
    std::ifstream stream(path,std::ios::binary|std::ios::ate);
    auto len=static_cast<std::streamoff>(stream.tellg());
    if (len<16 || len>1024*1024) return {};
    std::vector<BYTE> data(static_cast<size_t>(len));
    if (!stream.seekg(0).read(reinterpret_cast<char*>(data.data()),len)) return {};
    WIN32_FILE_ATTRIBUTE_DATA attrs{};
    if (!GetFileAttributesExW(file.c_str(),GetFileExInfoStandard,&attrs)) return {};
    Reader r{data};
    if (r.number()!=static_cast<int>(file.size())) return {};
    auto exact=r.take(file.size()*2),stamp=r.take(8);
    if (!r.valid || memcmp(exact.data(),file.data(),exact.size()) ||
        memcmp(stamp.data(),&attrs.ftLastWriteTime,8)) return {};
    Look look;
    return look.parse(r.rest) ? look : Look{};
} catch (...) { return {}; }
}
