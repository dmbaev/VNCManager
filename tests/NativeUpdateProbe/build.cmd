@echo off
setlocal
call "%~1\Common7\Tools\VsDevCmd.bat" -arch=x64 -host_arch=x64 >nul
if errorlevel 1 exit /b 1
cd /d "%~dp0"
cl /nologo /std:c++20 /EHsc /MT /O2 /DUNICODE /D_UNICODE /DPROBE_KIND=%~3 Probe.cpp /Fo"%~2\probe-%~3.obj" /Fe"%~2\probe-%~3.exe" shell32.lib /link /SUBSYSTEM:WINDOWS
exit /b %errorlevel%
