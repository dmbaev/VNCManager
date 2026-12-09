@echo off
setlocal
call "%~1\Common7\Tools\VsDevCmd.bat" -arch=x64 -host_arch=x64 >nul
if errorlevel 1 exit /b 1
cd /d "%~dp0"
rc /nologo /fo "%~2\launcher.res" Launcher.rc
if errorlevel 1 exit /b 1
cl /nologo /std:c++20 /EHsc /MT /O2 /DUNICODE /D_UNICODE /utf-8 Launcher.cpp /Fo"%~2\launcher.obj" /Fe"%~2\VNC Manager.exe" "%~2\launcher.res" user32.lib shell32.lib /link /SUBSYSTEM:WINDOWS
exit /b %errorlevel%
