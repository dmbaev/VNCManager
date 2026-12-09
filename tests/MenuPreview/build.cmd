@echo off
call "%~1\Common7\Tools\VsDevCmd.bat" -arch=x64 -host_arch=x64 >nul
if errorlevel 1 exit /b 1
cl /nologo /std:c++20 /EHsc /MT /O2 /DUNICODE /D_UNICODE "%~dp0Launcher.cpp" /Fo"%~2\MenuPreview.obj" /Fe"%~2\MenuPreview.exe" /link /SUBSYSTEM:WINDOWS
exit /b %errorlevel%
