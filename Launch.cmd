@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet publish src\StickmanStrikes.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None --nologo -o .
if errorlevel 1 goto failed
start "" "StickmanStrikes.exe" %*
if errorlevel 1 goto failed
popd
exit /b 0
:failed
popd
pause
exit /b 1
