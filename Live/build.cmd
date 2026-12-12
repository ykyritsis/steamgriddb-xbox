@echo off
rem Builds the live-control ASI plugin (x64). Run from anywhere; needs the VS C++ build tools.
setlocal
set HERE=%~dp0
for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set VS=%%i
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
if not exist "%HERE%out" mkdir "%HERE%out"
cl /nologo /LD /O2 /std:c++17 /EHs-c- /W3 /wd4100 /D_CRT_SECURE_NO_WARNINGS /I"%HERE%." "%HERE%live.cpp" /Fo"%HERE%out\\" /Fe"%HERE%out\optihelper_live.asi" /link /NOLOGO psapi.lib kernel32.lib user32.lib || exit /b 1
del /q "%HERE%out\optihelper_live.lib" "%HERE%out\optihelper_live.exp" "%HERE%out\*.obj" 2>nul
echo built %HERE%out\optihelper_live.asi
