@echo off
setlocal
for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vs=%%i"
if not defined vs exit /b 1
call "%vs%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
cl /nologo /LD /MT /O2 /W3 /DUNICODE /D_UNICODE /Fo"%~1\FinishActions.obj" "%~dp0FinishActions.cpp" /link /IMPLIB:"%~1\FinishActions.lib" user32.lib /OUT:"%~1\FinishActions.dll"
