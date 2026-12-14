@echo off
rem Regenerates Assets\logo.png and Assets\app.ico from
rem Assets\notification-logo.png and Assets\notification-icon.png.
setlocal EnableExtensions
pushd "%~dp0.."
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "TOOL=%TEMP%\NotifyUser-MakeAssets-%RANDOM%.exe"
"%CSC%" /nologo /noconfig /langversion:5 /target:exe /reference:System.dll /reference:System.Drawing.dll /out:"%TOOL%" tools\MakeAssets.cs || goto :fail
"%TOOL%" Assets || goto :fail
del /q "%TOOL%" >nul 2>&1
popd
exit /b 0
:fail
del /q "%TOOL%" >nul 2>&1
popd
exit /b 1
