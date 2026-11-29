@echo off
rem ============================================================
rem NoFences 本地编译脚本（无需安装 Visual Studio）
rem 工具链：系统自带 .NET Framework 4.8 MSBuild
rem          加 Roslyn 编译器包（首次运行自动下载，约 22 MB）
rem          加 Windows SDK 10.0A 工具（AL.exe，链接本地化资源）
rem 输出：最终产物在 out\Release\，中间产物在 out\obj\
rem 用法：双击运行或命令行执行 build.cmd
rem ============================================================

setlocal
set ROOT=%~dp0
set MSBUILD=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe
set SDKTOOLS=%ProgramFiles(x86)%\Microsoft SDKs\Windows\v10.0A\bin\NETFX 4.8 Tools\x64
set TOOLSET_DIR=%LOCALAPPDATA%\NoFencesTools\tasks\net472
set NUPKG_URL=https://nuget.azure.cn/v3-flatcontainer/microsoft.net.compilers.toolset/5.12.0/microsoft.net.compilers.toolset.5.12.0.nupkg

if not exist "%MSBUILD%" goto :err_msbuild
if not exist "%SDKTOOLS%\al.exe" if not exist "%SDKTOOLS%\..\al.exe" goto :err_sdk
if exist "%TOOLSET_DIR%\csc.exe" goto :build

echo [提示] 首次运行：下载 Roslyn 编译器包...
powershell -NoProfile -Command "New-Item -ItemType Directory -Force -Path '%LOCALAPPDATA%\NoFencesTools' | Out-Null; [Net.ServicePointManager]::SecurityProtocol='Tls12'; Invoke-WebRequest -Uri '%NUPKG_URL%' -OutFile '%LOCALAPPDATA%\NoFencesTools\compilers.nupkg'"
powershell -NoProfile -Command "Expand-Archive -Force -Path '%LOCALAPPDATA%\NoFencesTools\compilers.nupkg' -DestinationPath '%LOCALAPPDATA%\NoFencesTools'"
if not exist "%TOOLSET_DIR%\csc.exe" goto :err_download

:build
echo 编译中（Release / x64）...
"%MSBUILD%" "%ROOT%NoFences.sln" /p:Configuration=Release "/p:Platform=Any CPU" "/p:CscToolPath=%TOOLSET_DIR%" "/p:TargetFrameworkSDKToolsDirectory=%SDKTOOLS%" /nologo /v:m
if errorlevel 1 goto :err_build

echo.
echo [完成] 最终产物位于 %ROOT%out\Release\（中间产物在 out\obj\）
goto :eof

:err_msbuild
echo [错误] 未找到 %MSBUILD%，请确认系统已启用 .NET Framework 4.8
goto :eof

:err_sdk
echo [错误] 未找到 Windows SDK 工具（AL.exe），请安装 .NET Framework 4.8 开发组件
goto :eof

:err_download
echo [错误] Roslyn 编译器包下载或解压失败，请检查网络
goto :eof

:err_build
echo [错误] 编译失败
goto :eof
