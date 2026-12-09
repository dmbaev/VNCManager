#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>
#include <filesystem>
#include <fstream>
#include <string>
#include <vector>
#include <stdexcept>

namespace fs = std::filesystem;
struct Handle {
    HANDLE value = nullptr;
    explicit Handle(HANDLE h = nullptr) : value(h) {}
    ~Handle() { if (value && value != INVALID_HANDLE_VALUE) CloseHandle(value); }
    Handle(const Handle&) = delete;
    Handle& operator=(const Handle&) = delete;
};

static void require(bool condition, const char* error) { if (!condition) throw std::runtime_error(error); }
static std::wstring wide(const std::string& value) {
    int count = MultiByteToWideChar(CP_UTF8, 0, value.c_str(), -1, nullptr, 0);
    std::wstring result(count, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, value.c_str(), -1, result.data(), count);
    if (!result.empty()) result.pop_back();
    return result;
}
static fs::path executablePath() {
    std::wstring buffer(32768, L'\0');
    DWORD count = GetModuleFileNameW(nullptr, buffer.data(), static_cast<DWORD>(buffer.size()));
    require(count > 0 && count < buffer.size(), "Cannot locate launcher.");
    buffer.resize(count); return fs::path(buffer);
}
static bool hexToken(const std::wstring& value) {
    return value.size() == 32 && value.find_first_not_of(L"0123456789abcdef") == std::wstring::npos;
}
static void writeText(const fs::path& path, const std::string& text) {
    std::ofstream out(path, std::ios::binary | std::ios::trunc);
    out << text; out.flush(); require(out.good(), "Cannot write update state.");
}
static void hide(const fs::path& path) {
    auto attrs = GetFileAttributesW(path.c_str());
    if (attrs != INVALID_FILE_ATTRIBUTES) SetFileAttributesW(path.c_str(), attrs | FILE_ATTRIBUTE_HIDDEN);
}
// Explorer, antivirus and the just-exited application may briefly keep the app
// directory open. Retrying makes the atomic folder swap reliable without ever
// replacing a running application.
static void renameWithRetry(const fs::path& source, const fs::path& destination) {
    std::error_code error;
    for (int attempt = 0; attempt < 120; ++attempt) {
        error.clear();
        fs::rename(source, destination, error);
        if (!error) return;
        if (error.value() != ERROR_SHARING_VIOLATION && error.value() != ERROR_ACCESS_DENIED) break;
        Sleep(250);
    }
    throw fs::filesystem_error("rename", source, destination, error);
}
static PROCESS_INFORMATION start(const fs::path& path, const std::wstring& arguments = L"") {
    std::wstring command = L"\"" + path.wstring() + L"\" " + arguments;
    STARTUPINFOW startup{}; startup.cb = sizeof(startup);
    PROCESS_INFORMATION process{};
    require(CreateProcessW(path.c_str(), command.data(), nullptr, nullptr, FALSE, 0, nullptr,
        path.parent_path().c_str(), &startup, &process) != FALSE, "Cannot start application.");
    CloseHandle(process.hThread); process.hThread = nullptr;
    return process;
}
static bool pathMatches(HANDLE process, const fs::path& expected) {
    std::wstring buffer(32768, L'\0'); DWORD length = static_cast<DWORD>(buffer.size());
    if (!QueryFullProcessImageNameW(process, 0, buffer.data(), &length)) return false;
    buffer.resize(length);
    return _wcsicmp(buffer.c_str(), expected.c_str()) == 0;
}
static void recover(const fs::path& root) {
    auto pending = root / L".update-pending";
    auto app = root / L"app";
    auto backup = root / L".app-previous";
    if (!fs::exists(pending)) return;
    if (fs::exists(backup)) {
        if (fs::exists(app)) {
            Handle file(CreateFileW((app / L"VncTray.exe").c_str(), GENERIC_READ, 0, nullptr, OPEN_EXISTING, 0, nullptr));
            require(file.value != INVALID_HANDLE_VALUE, "An interrupted update is still running. Close VNC Manager and retry.");
        }
        // Both locations are fixed children of the installation, never supplied by the package.
        if (fs::exists(app)) fs::remove_all(app);
        fs::rename(backup, app);
        SetFileAttributesW(app.c_str(), GetFileAttributesW(app.c_str()) & ~FILE_ATTRIBUTE_HIDDEN);
    }
    fs::remove(pending);
}

static int applyUpdate(const fs::path& root, const std::wstring& stageName, DWORD oldPid, const std::wstring& token) {
    require(stageName.starts_with(L".update-") && hexToken(stageName.substr(8)) && hexToken(token), "Invalid update token.");
    auto stage = root / stageName;
    require(fs::is_directory(stage) && !(GetFileAttributesW(stage.c_str()) & FILE_ATTRIBUTE_REPARSE_POINT), "Invalid staging directory.");
    require(fs::is_regular_file(stage / L"app" / L"VncTray.exe"), "Staged application is missing.");
    auto app = root / L"app";
    auto backup = root / L".app-previous";
    auto pending = root / L".update-pending";
    auto ready = root / (L".update-ready-" + token);
    Handle oldProcess(OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, FALSE, oldPid));
    require(oldProcess.value && pathMatches(oldProcess.value, app / L"VncTray.exe"), "Update parent is not this installation.");
    writeText(stage / L"helper.ready", "ready");
    require(WaitForSingleObject(oldProcess.value, 30000) == WAIT_OBJECT_0, "Application did not close. Update cancelled.");
    bool backedUp = false;
    bool replaced = false;
    HANDLE child = nullptr;
    try {
        require(!fs::exists(pending), "An earlier update needs recovery. Restart the launcher.");
        { std::error_code ignored; fs::remove(root / L".last-update-error.txt", ignored); }
        if (fs::exists(backup)) fs::remove_all(backup);
        writeText(pending, "pending"); hide(pending);
        renameWithRetry(app, backup); backedUp = true; hide(backup);
        renameWithRetry(stage / L"app", app); replaced = true;
        auto process = start(app / L"VncTray.exe", L"--update-ready \"" + ready.wstring() + L"\"");
        child = process.hProcess;
        bool healthy = false;
        for (int i = 0; i < 240; ++i) {
            if (WaitForSingleObject(child, 250) == WAIT_OBJECT_0) break;
            if (fs::exists(ready)) {
                std::ifstream input(ready); DWORD pid = 0; input >> pid;
                if (pid == process.dwProcessId) { healthy = true; break; }
            }
        }
        require(healthy, "New version did not report a successful startup; previous version restored.");
        fs::remove(pending); // Commit before best-effort cleanup.
        CloseHandle(child); child = nullptr;
        std::error_code ignored;
        fs::remove(ready, ignored);
        fs::remove_all(backup, ignored);
        fs::remove_all(stage, ignored);
        fs::remove(root / L".last-update-error.txt", ignored);
        return 0;
    }
    catch (const std::exception& error) {
        if (child) { TerminateProcess(child, 1); WaitForSingleObject(child, 5000); CloseHandle(child); }
        try {
            if (replaced && fs::exists(app)) renameWithRetry(app, stage / L"failed-app");
            if (backedUp) {
                renameWithRetry(backup, app);
                SetFileAttributesW(app.c_str(), GetFileAttributesW(app.c_str()) & ~FILE_ATTRIBUTE_HIDDEN);
            }
            fs::remove(pending);
            std::error_code ignored; fs::remove(ready, ignored);
            writeText(root / L".last-update-error.txt", error.what());
            if (fs::exists(app / L"VncTray.exe")) { auto process = start(app / L"VncTray.exe"); CloseHandle(process.hProcess); }
        }
        catch (...) { /* pending and backup remain available for recovery on the next launcher run. */ }
        throw;
    }
}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR arguments, int) {
    fs::path root;
    bool updating = false;
    try {
        root = executablePath().parent_path();
        // The updater may be started by app\VncTray.exe. Do not retain that
        // inherited working directory while renaming app to the backup folder.
        require(SetCurrentDirectoryW(root.c_str()) != FALSE, "Cannot access installation directory.");
        int count = 0; auto argv = CommandLineToArgvW(GetCommandLineW(), &count);
        require(argv != nullptr, "Cannot parse arguments.");
        std::vector<std::wstring> args(argv, argv + count); LocalFree(argv);
        updating = count > 1 && args[1] == L"--apply-update";
        Handle lock(CreateFileW((root / L".update.lock").c_str(), updating ? GENERIC_READ | GENERIC_WRITE : GENERIC_READ,
            updating ? 0 : FILE_SHARE_READ, nullptr, updating ? OPEN_ALWAYS : OPEN_EXISTING, FILE_ATTRIBUTE_HIDDEN, nullptr));
        const auto lockError = GetLastError();
        require(lock.value != INVALID_HANDLE_VALUE || (!updating && lockError == ERROR_FILE_NOT_FOUND),
            "Update is in progress or installation directory is not accessible.");
        if (updating) {
            require(count == 5, "Invalid update arguments.");
            size_t consumed = 0; auto pid = std::stoul(args[3], &consumed);
            require(consumed == args[3].size() && pid != 0, "Invalid process ID.");
            return applyUpdate(root, args[2], pid, args[4]);
        }
        recover(root);
        require(fs::exists(root / L"app" / L"VncTray.exe"), "app\\VncTray.exe is missing. Copy the entire VNC Manager folder.");
        auto process = start(root / L"app" / L"VncTray.exe", arguments);
        CloseHandle(process.hProcess);
        return 0;
    }
    catch (const std::exception& error) {
        if (updating) {
            try { writeText(root / L".last-update-error.txt", error.what()); } catch (...) {}
        }
        else MessageBoxW(nullptr, wide(error.what()).c_str(), L"VNC Manager", MB_OK | MB_ICONERROR);
        return 1;
    }
}
