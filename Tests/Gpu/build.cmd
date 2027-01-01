@echo off
setlocal
if not defined VCToolsInstallDir call "%ProgramFiles%\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat"
if errorlevel 1 exit /b 1
pushd "%~dp0..\bin\Release\net10.0-windows" || exit /b 1
cl /nologo /W4 /O2 /LD /MT /EHsc "%~dp0Presenter.cpp" /link d3d9.lib d3d11.lib d3dcompiler.lib user32.lib /out:GpuProbe.dll
set result=%errorlevel%
popd
exit /b %result%
