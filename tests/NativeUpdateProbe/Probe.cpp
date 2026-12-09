#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>
#include <filesystem>
#include <fstream>
#include <string>
#ifndef PROBE_KIND
#define PROBE_KIND 0
#endif
int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int) {
    wchar_t buffer[32768]; GetModuleFileNameW(nullptr,buffer,32768);
    auto root=std::filesystem::path(buffer).parent_path().parent_path();
    int count=0; auto args=CommandLineToArgvW(GetCommandLineW(),&count);
    bool parent=count>1 && std::wstring(args[1])==L"--parent";
    if (!parent && PROBE_KIND==2) { LocalFree(args); return 7; }
    if (!parent) {
        { std::ofstream report(root/L"probe-started.txt"); report << PROBE_KIND << " " << GetCurrentProcessId(); }
        if(count==3 && std::wstring(args[1])==L"--update-ready") {
            std::ofstream ready{std::filesystem::path(args[2])}; ready << GetCurrentProcessId();
        }
    }
    LocalFree(args);
    auto stop=root/(L"stop-"+std::to_wstring(GetCurrentProcessId()));
    while(!std::filesystem::exists(stop)) Sleep(100);
    return 0;
}
