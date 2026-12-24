@echo off
chcp 936 >nul
setlocal EnableExtensions

set "ROOT=%~dp0"
if "%ROOT:~-1%"=="\" set "ROOT=%ROOT:~0,-1%"

echo ==================================================
echo   VibeDream 快速全栈验证 (FastVerify)
echo ==================================================

echo [1/4] 前端代码规范与静态类型校验 (Biome + TypeScript)...
pushd "%ROOT%\src\vibedream-web"
call npm run lint
if errorlevel 1 (
    popd
    echo [失败] Biome 代码校验未通过。
    goto :HALT_ERR
)
call npm run typecheck
if errorlevel 1 (
    popd
    echo [失败] TypeScript 类型检查未通过。
    goto :HALT_ERR
)

echo [2/4] 前端 Vitest 单元测试与生产打包...
call npm test
if errorlevel 1 (
    popd
    echo [失败] 前端单元测试未通过。
    goto :HALT_ERR
)
call npm run build
if errorlevel 1 (
    popd
    echo [失败] 前端 Vite 生产打包失败。
    goto :HALT_ERR
)
popd

echo [3/4] C# 解决方案编译 (Desktop + Core + Cli + Launcher)...
dotnet build "%ROOT%\VibeDream.sln" -c Debug --nologo
if errorlevel 1 (
    echo [失败] C# 解决方案编译失败。
    goto :HALT_ERR
)

echo [4/4] C# Core 与 CLI 端到端 xUnit 测试...
dotnet test "%ROOT%\VibeDream.sln" -c Debug --no-build --nologo
if errorlevel 1 (
    echo [失败] C# 单元测试未通过。
    goto :HALT_ERR
)

echo.
echo [成功] VibeDream 前端 + 后端 + CLI 全栈验证全部通过！
set "EXIT_CODE=0"
goto :HALT

:HALT_ERR
set "EXIT_CODE=1"

:HALT
if not "%VIBE_NON_INTERACTIVE%"=="1" pause
exit /b %EXIT_CODE%