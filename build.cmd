@echo off
rem Builds publish\NotifyUser.exe with the C# 5 compiler that ships with
rem .NET Framework 4.x. No .NET SDK and no NuGet packages are used.
setlocal EnableExtensions
pushd "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] csc.exe not found: %CSC%
    echo         .NET Framework 4.x ^(x64^) is required.
    goto :fail
)

for %%F in (Assets\logo.png Assets\app.ico app.manifest) do (
    if not exist "%%F" (
        echo [ERROR] Required file is missing: %%F
        goto :fail
    )
)

if not exist "publish" mkdir "publish" || goto :fail
if exist "publish\NotifyUser.exe" del /f /q "publish\NotifyUser.exe" || goto :fail

echo Compiler: %CSC%
"%CSC%" /nologo /noconfig /langversion:5 /target:exe /platform:x64 ^
  /optimize+ /debug- /warn:4 /warnaserror+ /utf8output /codepage:65001 ^
  /out:"publish\NotifyUser.exe" ^
  /win32manifest:"app.manifest" ^
  /win32icon:"Assets\app.ico" ^
  /resource:Assets\logo.png,NotifyUser.Assets.logo.png ^
  /reference:System.dll ^
  /reference:System.Drawing.dll ^
  /reference:System.Windows.Forms.dll ^
  AppLogger.cs ^
  AppPaths.cs ^
  ChildProtocol.cs ^
  CommandLine.cs ^
  Config.cs ^
  ConfigLoader.cs ^
  Json.cs ^
  MarkdownParser.cs ^
  NativeMethods.cs ^
  NotifyForm.cs ^
  Program.cs ^
  ResponseService.cs ^
  SafeFileSystem.cs ^
  SessionLauncher.cs ^
  TextContentLoader.cs ^
  Theme.cs
if errorlevel 1 (
    echo [ERROR] Compilation failed.
    goto :fail
)

copy /y "NotifyUser.json" "publish\NotifyUser.json" >nul || goto :fail
copy /y "Run-NotifyUserAsSystem.ps1" "publish\Run-NotifyUserAsSystem.ps1" >nul || goto :fail
copy /y "README.md" "publish\README.md" >nul || goto :fail

rem Explorer caches icons by path: refresh it so the new icon shows up.
if exist "%WINDIR%\System32\ie4uinit.exe" "%WINDIR%\System32\ie4uinit.exe" -show >nul 2>&1

for %%F in ("publish\NotifyUser.exe") do echo Built: %%~fF (%%~zF bytes)
popd
exit /b 0

:fail
popd
exit /b 1
