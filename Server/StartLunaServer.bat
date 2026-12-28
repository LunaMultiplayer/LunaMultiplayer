@echo off
setlocal enabledelayedexpansion

rem ============================================================================
rem  LunaServer launcher
rem ----------------------------------------------------------------------------
rem  Pre-flight check that ensures the required .NET Runtime is installed before
rem  we hand off to Server.exe. Needed because when the runtime is missing,
rem  apphost's native "You must install .NET to run this application" message
rem  flashes past too quickly to read when users double-click Server.exe, so
rem  they never see why the window closed.
rem
rem  Use this .bat file to start the server on Windows. Server.exe still works
rem  on its own when the runtime is already installed.
rem
rem  Linux note: there is no separate linux-specific LMP server package
rem  required for normal use. Use the regular Server release and install the
rem  .NET runtime on the Linux host.
rem ============================================================================

rem Major version of the .NET runtime LunaServer needs. Keep in sync with
rem TargetFramework in Server.csproj. This is the only line to change in this file.
set "REQUIRED_DOTNET_MAJOR=10"

set "SCRIPT_DIR=%~dp0"
set "SERVER_EXE=%SCRIPT_DIR%Server.exe"

if not exist "%SERVER_EXE%" (
    echo.
    echo ERROR: Could not find Server.exe next to this launcher.
    echo Expected at: %SERVER_EXE%
    echo.
    pause
    exit /b 1
)

set "FOUND_REQUIRED_RUNTIME="
set "DOTNET_AVAILABLE="

rem 'dotnet --list-runtimes' prints one line per installed runtime, e.g.
rem   Microsoft.NETCore.App X.Y.Z [C:\Program Files\dotnet\shared\...]
rem We only accept a match on the base "Microsoft.NETCore.App" moniker whose
rem major version is the required one - that's the one LunaServer actually needs.
for /f "usebackq tokens=1,2,*" %%A in (`dotnet --list-runtimes 2^>nul`) do (
    set "DOTNET_AVAILABLE=1"
    if /i "%%A"=="Microsoft.NETCore.App" (
        for /f "tokens=1 delims=." %%V in ("%%B") do (
            if "%%V"=="%REQUIRED_DOTNET_MAJOR%" set "FOUND_REQUIRED_RUNTIME=1"
        )
    )
)

rem Self-contained packages ship the runtime next to Server.exe, so there is
rem nothing to install.
if exist "%SCRIPT_DIR%coreclr.dll" set "FOUND_REQUIRED_RUNTIME=1"

if not defined FOUND_REQUIRED_RUNTIME (
    echo.
    echo ========================================================================
    echo  ERROR: The .NET %REQUIRED_DOTNET_MAJOR% Runtime is not installed.
    echo ------------------------------------------------------------------------
    echo  LunaServer requires the .NET %REQUIRED_DOTNET_MAJOR%.0 Runtime to run.
    echo.
    echo  Please download and install it from:
    echo    https://dotnet.microsoft.com/en-us/download/dotnet/%REQUIRED_DOTNET_MAJOR%.0
    echo.
    echo  On that page pick the "Runtime" ^(or "ASP.NET Core Runtime"^) download
    echo  that matches your operating system and architecture, then re-run this
    echo  launcher.
    echo.
    if defined DOTNET_AVAILABLE (
        echo  Currently installed .NET runtimes on this machine:
        echo.
        dotnet --list-runtimes 2>nul
    ) else (
        echo  No .NET installation was detected at all ^(the 'dotnet' command is
        echo  not on PATH^).
    )
    echo ========================================================================
    echo.
    pause
    exit /b 1
)

rem Runtime looks good - launch the server in this window so its output is
rem visible, and keep the window open afterwards if it exits with an error.
"%SERVER_EXE%" %*
set "EXIT_CODE=%ERRORLEVEL%"

if not "%EXIT_CODE%"=="0" (
    echo.
    echo Server exited with code %EXIT_CODE%.
    pause
)

exit /b %EXIT_CODE%
