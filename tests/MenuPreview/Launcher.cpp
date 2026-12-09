#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <filesystem>
#include <string>
int WINAPI wWinMain(HINSTANCE,HINSTANCE,PWSTR,int) {
    wchar_t path[32768]{}; GetModuleFileNameW(nullptr,path,32768);
    auto exe=std::filesystem::path(path).parent_path()/L"VNCManager"/L"app"/L"VncTray.exe";
    std::wstring command=L"\""+exe.wstring()+L"\" --preview-tray-menu";
    STARTUPINFOW startup{}; startup.cb=sizeof(startup); PROCESS_INFORMATION process{};
    if(!CreateProcessW(exe.c_str(),command.data(),nullptr,nullptr,FALSE,0,nullptr,exe.parent_path().c_str(),&startup,&process)) return 1;
    CloseHandle(process.hThread); CloseHandle(process.hProcess); return 0;
}
