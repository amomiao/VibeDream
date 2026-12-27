@echo off
chcp 65001 >nul
setlocal EnableExtensions

set "ROOT=%~dp0"
if "%ROOT:~-1%"=="\" set "ROOT=%ROOT:~0,-1%"

echo ==================================================
echo   VibeDream 桌面端 + CLI 发布构建 (BuildRelease)
echo ==================================================

echo [1/5] 停止运行中的 VibeDream 进程以释放文件锁...
taskkill /F /IM VibeDreamDesktop.exe >nul 2>&1
taskkill /F /IM VibeDreamLauncher.exe >nul 2>&1

echo [2/5] 构建前端静态产物到 VibeDream.Desktop\wwwroot...
pushd "%ROOT%\src\vibedream-web"
call npm run build
if errorlevel 1 (
    popd
    echo [失败] 前端生产打包失败。
    goto :HALT_ERR
)
popd

echo [3/5] 发布桌面宿主 dist\VibeDreamDesktop（同步统一 mods 与 templates 真源）...
if exist "%ROOT%\dist\VibeDreamDesktop\mods" rmdir /S /Q "%ROOT%\dist\VibeDreamDesktop\mods"
if exist "%ROOT%\dist\VibeDreamDesktop\templates" rmdir /S /Q "%ROOT%\dist\VibeDreamDesktop\templates"
dotnet publish "%ROOT%\src\VibeDream.Desktop\VibeDream.Desktop.csproj" -c Release -r win-x64 --self-contained false -o "%ROOT%\dist\VibeDreamDesktop" --nologo
if errorlevel 1 (
    echo [失败] VibeDreamDesktop 发布失败。
    goto :HALT_ERR
)

echo [4/5] 发布 Agent 命令行桥 dist\VibeDreamCli（同步统一 mods 与 templates 真源）...
if exist "%ROOT%\dist\VibeDreamCli\mods" rmdir /S /Q "%ROOT%\dist\VibeDreamCli\mods"
if exist "%ROOT%\dist\VibeDreamCli\templates" rmdir /S /Q "%ROOT%\dist\VibeDreamCli\templates"
dotnet publish "%ROOT%\src\VibeDream.Cli\VibeDream.Cli.csproj" -c Release -r win-x64 --self-contained false -o "%ROOT%\dist\VibeDreamCli" --nologo
if errorlevel 1 (
    echo [失败] VibeDreamCli 发布失败。
    goto :HALT_ERR
)

echo [5/5] 发布根目录单文件零黑框启动器 VibeDreamLauncher.exe...
dotnet publish "%ROOT%\src\VibeDream.Launcher\VibeDream.Launcher.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o "%ROOT%\dist\VibeDreamLauncher" --nologo
if errorlevel 1 (
    echo [失败] VibeDreamLauncher 发布失败。
    goto :HALT_ERR
)
copy /Y "%ROOT%\dist\VibeDreamLauncher\VibeDreamLauncher.exe" "%ROOT%\VibeDreamLauncher.exe" >nul

echo.
echo [成功] Release 构建完成！
echo   - 启动入口: %ROOT%\VibeDreamLauncher.exe
echo   - 桌面宿主: %ROOT%\dist\VibeDreamDesktop\VibeDreamDesktop.exe
echo   - CLI 桥接: %ROOT%\dist\VibeDreamCli\vibedream.exe
set "EXIT_CODE=0"
goto :HALT

:HALT_ERR
set "EXIT_CODE=1"

:HALT
if not "%VIBE_NON_INTERACTIVE%"=="1" pause
exit /b %EXIT_CODE%