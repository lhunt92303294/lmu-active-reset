@echo off
setlocal
rem LMU Active Reset - builds the program folder and the installer into the "dist" folder next to this file:
rem   dist\LMU Active Reset\                  the program folder (runs as it is)
rem   dist\LMU Active Reset Setup <ver>.exe   the installer to hand out
rem
rem Needs the .NET 10 SDK (installed with Visual Studio 2026, ".NET desktop development" workload).
rem On GitHub Actions (CI set) it never waits for a key and prints the build log when something fails.

rem pushd also works for network / OneDrive paths (\\server\...), where "cd" fails
pushd "%~dp0" || goto :nofolder
set "ROOT=%CD%"
set "PROJ=%ROOT%\src\LmuActiveReset\LmuActiveReset.csproj"
set "SETUPPROJ=%ROOT%\src\Setup\Setup.csproj"
if not exist "%PROJ%" goto :noproject
if not exist "%SETUPPROJ%" goto :noproject
if not exist "%ROOT%\third_party\sector-runtime\bin\lmu-physical-reset-v28-25661166.dll" goto :noruntime

where dotnet >nul 2>nul
if errorlevel 1 goto :nodotnet

rem change together with <Version> in both .csproj files and AppInfo.Version
set "VERSION=0.11.3"
set "NAME=LMU Active Reset"
set "DIST=%ROOT%\dist"
set "OUT=%DIST%\%NAME%"
set "WORK=%ROOT%\obj-setup"
set "ZIP=%WORK%\payload.zip"
set "UNEXE=%WORK%\uninstall\Setup.exe"
set "UNNAME=Uninstall %NAME%.exe"
set "SETUPEXE=%DIST%\%NAME% Setup %VERSION%.exe"
set "LOG=%ROOT%\build-log.txt"
if exist "%LOG%" del /q "%LOG%"
if not exist "%DIST%" mkdir "%DIST%"

rem Sector build packs for other LMU builds (third_party\sector-native\layouts): rebuilt here when Zig is found,
rem in %ZIG% or C:\zig\zig.exe. Without Zig the packs already in third_party\sector-runtime\builds are used.
if not defined ZIG if exist "C:\zig\zig.exe" set "ZIG=C:\zig\zig.exe"
if not defined ZIG (
  echo Zig not found - Sector build packs are not rebuilt ^(set ZIG=...\zig.exe or unzip Zig to C:\zig^).
  goto :packsdone
)
echo.
echo ==== Sector build packs ====
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\third_party\sector-native\Build-SectorPack.ps1" -ZigPath "%ZIG%"
if errorlevel 1 (
  echo.
  echo The Sector build packs could not be built - see the messages above.
  if not defined CI pause
  popd
  exit /b 1
)
:packsdone

echo.
echo ==== %NAME% ====
echo Building the program... (the first build downloads packages and takes a minute)
rem start from an empty program folder, so no files of an older version end up in the installer
if exist "%OUT%" rmdir /s /q "%OUT%" 2>nul
dotnet publish "%PROJ%" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=none -o "%OUT%" >> "%LOG%" 2>&1
if errorlevel 1 goto :failed
rem the .exe stores the name of its .dll, so it can carry the friendly name
if exist "%OUT%\%NAME%.exe" del /q "%OUT%\%NAME%.exe"
ren "%OUT%\LmuActiveReset.exe" "%NAME%.exe"
if errorlevel 1 goto :failed

echo Building the installer...
if exist "%WORK%" rmdir /s /q "%WORK%"
rem 1) the uninstaller (same project, no program inside)
dotnet build "%SETUPPROJ%" -c Release --no-incremental -o "%WORK%\uninstall" >> "%LOG%" 2>&1
if errorlevel 1 goto :failed
rem 2) zip of the program folder + the uninstaller
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; Add-Type -AssemblyName System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::CreateFromDirectory($env:OUT, $env:ZIP, [IO.Compression.CompressionLevel]::Optimal, $false); $z=[IO.Compression.ZipFile]::Open($env:ZIP, 'Update'); [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, $env:UNEXE, $env:UNNAME); $z.Dispose()" >> "%LOG%" 2>&1
if errorlevel 1 goto :failed
rem 3) the setup with the zip inside
dotnet build "%SETUPPROJ%" -c Release --no-incremental "-p:Payload=%ZIP%" -o "%WORK%\setup" >> "%LOG%" 2>&1
if errorlevel 1 goto :failed
copy /y "%WORK%\setup\Setup.exe" "%SETUPEXE%" >nul
if errorlevel 1 goto :failed
if exist "%WORK%" rmdir /s /q "%WORK%"

echo.
echo Done.
echo   Installer:      "%SETUPEXE%"
echo   Program folder: "%OUT%\%NAME%.exe"
echo.
echo Hand out the "%NAME% Setup %VERSION%.exe" file - it installs, updates and adds an uninstaller.
echo The program folder also runs as it is (keep the whole folder together).
if not defined CI pause
popd
exit /b 0

rem ------------------------------------------------------------------ messages
:failed
echo.
echo The build FAILED. The details are in build-log.txt - send that file to get help.
echo.
if defined CI type "%LOG%"
findstr /i /c:"error" "%LOG%"
if not defined CI pause
popd
exit /b 1

:noproject
echo.
echo The project files were not found next to build.bat:
echo   "%PROJ%"
echo.
echo Most likely build.bat was started from inside a zip file. Windows then copies only this one
echo file to a temporary folder. Extract the WHOLE zip first (right-click the zip - "Extract All..."),
echo open the extracted folder and double-click build.bat there.
echo.
if not defined CI pause
popd
exit /b 1

:noruntime
echo.
echo The reset runtime is missing: third_party\sector-runtime\bin\lmu-physical-reset-v28-25661166.dll
echo This copy of the source is incomplete - clone or extract it again.
if not defined CI pause
popd
exit /b 1

:nodotnet
echo The .NET SDK was not found. Install Visual Studio 2026 with ".NET desktop development",
echo or the .NET 10 SDK from https://dotnet.microsoft.com/download
if not defined CI pause
popd
exit /b 1

:nofolder
echo Cannot open the folder of this file: "%~dp0"
if not defined CI pause
exit /b 1
