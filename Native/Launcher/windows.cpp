#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <shlobj.h>
#include <wrl/client.h>
#include <string>

using Microsoft::WRL::ComPtr;
using std::wstring;

namespace {
constexpr wchar_t appKey[] = L"Software\\Microsoft\\Windows\\CurrentVersion\\App Paths\\nijirank.exe";
constexpr wchar_t lockName[] = L"Local\\com.ayathmi.nijirank.SystemSearch";
constexpr DWORD capacity = 32768;

HRESULT lastError() { return HRESULT_FROM_WIN32(GetLastError()); }

HRESULT readTarget(wchar_t* buffer) {
    DWORD bytes = capacity * sizeof(wchar_t);
    LSTATUS status = RegGetValueW(HKEY_CURRENT_USER, appKey, nullptr,
        RRF_RT_REG_SZ | RRF_RT_REG_EXPAND_SZ | RRF_ZEROONFAILURE, nullptr, buffer, &bytes);
    if (status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND) {
        buffer[0] = 0;
        return S_OK;
    }
    return HRESULT_FROM_WIN32(status);
}

HRESULT writeTarget(const wchar_t* target) {
    if (!*target) {
        LSTATUS status = RegDeleteKeyW(HKEY_CURRENT_USER, appKey);
        if (status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND) return S_OK;
        return HRESULT_FROM_WIN32(status);
    }
    DWORD bytes = static_cast<DWORD>((wcslen(target) + 1) * sizeof(wchar_t));
    return HRESULT_FROM_WIN32(RegSetKeyValueW(HKEY_CURRENT_USER, appKey, nullptr, REG_SZ, target, bytes));
}

HRESULT saveShortcut(const wstring& exe, const wchar_t* file) {
    ComPtr<IShellLinkW> link;
    HRESULT hr = CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&link));
    if (SUCCEEDED(hr)) hr = link->SetPath(exe.c_str());
    if (SUCCEEDED(hr)) hr = link->SetWorkingDirectory(exe.substr(0, exe.find_last_of(L'\\') + 1).c_str());
    if (SUCCEEDED(hr)) hr = link->SetIconLocation(exe.c_str(), 0);
    ComPtr<IPersistFile> persist;
    if (SUCCEEDED(hr)) hr = link.As(&persist);
    if (SUCCEEDED(hr)) hr = persist->Save(file, TRUE);
    return hr;
}

HRESULT update(bool enable) {
    PWSTR raw = nullptr;
    HRESULT hr = SHGetKnownFolderPath(FOLDERID_Programs, enable ? KF_FLAG_CREATE : KF_FLAG_DONT_VERIFY,
                                      nullptr, &raw);
    if (FAILED(hr)) return hr;
    wstring shortcut(raw);
    CoTaskMemFree(raw);
    shortcut += L"\\Nijirank.lnk";

    if (!enable) {
        // All installations share both names. Any copy may unregister the currently selected one.
        if (!DeleteFileW(shortcut.c_str())) {
            DWORD err = GetLastError();
            if (err != ERROR_FILE_NOT_FOUND && err != ERROR_PATH_NOT_FOUND) return HRESULT_FROM_WIN32(err);
        }
        SHChangeNotify(SHCNE_DELETE, SHCNF_PATHW, shortcut.c_str(), nullptr);
        return writeTarget(L"");
    }

    wchar_t executable[capacity], previous[capacity];
    DWORD size = GetModuleFileNameW(nullptr, executable, capacity);
    if (!size || size >= capacity) return lastError();
    hr = readTarget(previous);
    if (FAILED(hr)) return hr;
    bool exists = GetFileAttributesW(shortcut.c_str()) != INVALID_FILE_ATTRIBUTES;
    wstring temp = shortcut + L"." + std::to_wstring(GetCurrentProcessId()) + L".tmp";
    hr = saveShortcut(executable, temp.c_str());
    if (SUCCEEDED(hr)) hr = writeTarget(executable);
    if (SUCCEEDED(hr) && !MoveFileExW(temp.c_str(), shortcut.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)) {
        hr = lastError();
        writeTarget(previous);
    }
    if (FAILED(hr)) DeleteFileW(temp.c_str());
    else SHChangeNotify(exists ? SHCNE_UPDATEITEM : SHCNE_CREATE, SHCNF_PATHW, shortcut.c_str(), nullptr);
    return hr;
}
}

extern "C" __declspec(dllexport) HRESULT __cdecl nr_launcher_target(wchar_t* path, DWORD count) {
    if (!path || count < capacity) return E_INVALIDARG;
    return readTarget(path);
}

extern "C" __declspec(dllexport) HRESULT __cdecl nr_launcher_set(int enable) {
    HANDLE lock = CreateMutexW(nullptr, FALSE, lockName);
    if (!lock) return lastError();
    DWORD wait = WaitForSingleObject(lock, 3000);
    if (wait != WAIT_OBJECT_0 && wait != WAIT_ABANDONED) {
        HRESULT hr = wait == WAIT_TIMEOUT ? HRESULT_FROM_WIN32(ERROR_TIMEOUT) : lastError();
        CloseHandle(lock);
        return hr;
    }
    HRESULT init = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    HRESULT result = init;
    if (SUCCEEDED(init) || init == RPC_E_CHANGED_MODE) {
        try { result = update(enable != 0); }
        catch (...) { result = E_OUTOFMEMORY; }
    }
    if (SUCCEEDED(init)) CoUninitialize();
    ReleaseMutex(lock);
    CloseHandle(lock);
    return result;
}
