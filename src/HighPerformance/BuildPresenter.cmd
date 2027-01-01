@echo off
setlocal
if not defined VCToolsInstallDir call "%~2" || exit /b 1
pushd "%~1" || exit /b 1
cl /nologo /W4 /O2 /LD /MT /EHsc "%~dp0Presenter.cpp" /link d3d9.lib d3d11.lib d3dcompiler.lib user32.lib /out:MacConnect.Gpu.dll
set result=%errorlevel%
popd
exit /b %result%
