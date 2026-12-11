@echo off
REM SLANG-compiler setup (Windows)
REM
REM Downloads the external tools that are not in the release zip, into tools\ and images\
REM next to this script (the extracted zip folder, or the repo root):
REM   required : NDC, HuDisk (.NET, ASCII-writable fork), AILZ80ASM (the assembler)
REM   optional : S-OS boot disk (images\templates\SOSPROG.D88)
REM              pseudo DOS for MSX 0.16 disk (images\dosformsx.dsk)
REM The MSX ROM disk tools (tools\romdisk\) are bundled and are not downloaded here.
REM
REM Usage: setupenv.bat
REM Run this BEFORE install.bat (install copies tools\ and images\ from this folder).
REM Needs curl and tar (both come with Windows 10 1803 and later; tar also extracts .zip).
REM This file is ASCII only, so cmd.exe reads it the same with any code page.

setlocal
cd /d "%~dp0"
set "ROOT=%~dp0"
set "TOOLPATH=%~dp0tools\"
set "SKIPPED=0"

where curl >nul 2>&1
if errorlevel 1 ( set "WHAT=curl is not installed. Install curl and run setupenv again." & goto FAIL )
where tar >nul 2>&1
if errorlevel 1 ( set "WHAT=tar is not installed. Install tar (Windows 10 1803 or later has it) and run setupenv again." & goto FAIL )

if not exist images\templates mkdir images\templates
if not exist tools mkdir tools
if exist temp rmdir /s /q temp
mkdir temp
cd temp

REM ---- NDC (required: disk images for lsx / x1 / msx) ----
curl -fsSL https://euee.web.fc2.com/tool/NDC0A08.ZIP -o NDC0A08.ZIP
if errorlevel 1 ( set "WHAT=could not download NDC" & goto FAIL )
tar -xf NDC0A08.ZIP
if errorlevel 1 ( set "WHAT=could not extract NDC0A08.ZIP" & goto FAIL )
copy /Y NDC.exe "%TOOLPATH%" >nul
if errorlevel 1 ( set "WHAT=could not put NDC.exe in %TOOLPATH%" & goto FAIL )
echo   done: NDC -^> tools\NDC.exe

REM ---- HuDisk (required: S-OS / HuBASIC disks; ASCII-writable fork) ----
curl -fsSL https://github.com/ho-ogino/HuDisk/raw/feature/write-ascii-mode/HuDisk.exe -o HuDisk.exe
if errorlevel 1 ( set "WHAT=could not download HuDisk.exe" & goto FAIL )
copy /Y HuDisk.exe "%TOOLPATH%" >nul
if errorlevel 1 ( set "WHAT=could not put HuDisk.exe in %TOOLPATH%" & goto FAIL )
echo   done: HuDisk -^> tools\HuDisk.exe

REM ---- AILZ80ASM (required: the assembler) ----
set "AILZNAME=AILZ80ASM.win-x64.v1.0.31.zip"
curl -fsSL https://github.com/AILight/AILZ80ASM/releases/download/v1.0.31/%AILZNAME% -o %AILZNAME%
if errorlevel 1 ( set "WHAT=could not download AILZ80ASM" & goto FAIL )
tar -xf %AILZNAME%
if errorlevel 1 ( set "WHAT=could not extract %AILZNAME%" & goto FAIL )
copy /Y AILZ80ASM.exe "%TOOLPATH%" >nul
if errorlevel 1 ( set "WHAT=could not put AILZ80ASM.exe in %TOOLPATH%" & goto FAIL )
echo   done: AILZ80ASM -^> tools\AILZ80ASM.exe

REM (The old CP/M emulator cpm.exe is no longer downloaded; RunCPM is bundled
REM under tools\runcpm\ instead. See tools\runcpm\README.md.)

REM ---- S-OS boot disk (optional: sos / sosx1 / sosmz2500 --emit disk) ----
REM images\templates\SOSPROG.D88 is the pristine template slangbuild --emit disk copies from.
curl -fsSL http://www.retropc.net/ohishi/s-os/SWXCV110.zip -o SWXCV110.zip
if errorlevel 1 goto SOS_SKIP
tar -xf SWXCV110.zip
if errorlevel 1 goto SOS_SKIP
if exist SOSPROG.D88 del SOSPROG.D88
ren SWXCV110.d88 SOSPROG.D88
if errorlevel 1 goto SOS_SKIP
"%TOOLPATH%HuDisk.exe" SOSPROG.D88 -a ..\env\S-OS\AUTOEXEC.BAT --ascii
if errorlevel 1 goto SOS_SKIP
copy /Y SOSPROG.D88 ..\images\templates\ >nul
if errorlevel 1 goto SOS_SKIP
echo   done: S-OS disk -^> images\templates\SOSPROG.D88
goto SOS_END
:SOS_SKIP
echo Warning: could not make the S-OS disk (images\templates\SOSPROG.D88). sos / sosx1 / sosmz2500 --emit disk need it. Run setupenv again later.
set "SKIPPED=1"
:SOS_END

REM LSX-Dodgers cannot be fetched and edited (its disk format is not readable by NDC), so it is not set up here.

REM ---- pseudo DOS for MSX 0.16 (optional: images\dosformsx.dsk with AUTOEXEC.BAT) ----
curl -fsSL https://github.com/tablacus/dosformsx/releases/download/0.16/dosformsx_016.zip -o dosformsx_016.zip
if errorlevel 1 goto DFM_SKIP
tar -xf dosformsx_016.zip
if errorlevel 1 goto DFM_SKIP
"%TOOLPATH%NDC.exe" P dosformsx.dsk 0 ..\env\LSX-Dodgers\AUTOEXEC.BAT
if errorlevel 1 goto DFM_SKIP
copy /Y dosformsx.dsk ..\images\ >nul
if errorlevel 1 goto DFM_SKIP
echo   done: pseudo DOS for MSX disk -^> images\dosformsx.dsk
goto DFM_END
:DFM_SKIP
echo Warning: could not make images\dosformsx.dsk (pseudo DOS for MSX 0.16). Run setupenv again later.
set "SKIPPED=1"
:DFM_END

cd /d "%ROOT%"
rmdir /s /q temp

REM ---- WLA-DX (only for the banjo (Furnace) sound driver samples) ----
where wla-z80 >nul 2>&1
if errorlevel 1 goto WLA_NOTE
where wlalink >nul 2>&1
if errorlevel 1 goto WLA_NOTE
echo   done: WLA-DX (wla-z80 / wlalink) is on PATH
goto WLA_END
:WLA_NOTE
echo.
echo Note: WLA-DX (wla-z80 / wlalink) is not on PATH.
echo   It is only needed for the banjo (Furnace) sound driver samples (examples\X1_BANJO*).
echo   Get it from https://github.com/vhelin/wla-dx and put it on PATH if you need it.
:WLA_END

echo.
echo setupenv finished.
if "%SKIPPED%"=="1" echo Some optional items were skipped (see the Warning lines above).
echo.
echo Next: install.bat
call :PAUSE_IF_CLICKED
exit /b 0

:FAIL
echo.
echo Error: %WHAT%
echo setupenv stopped. Fix the problem above and run setupenv again.
cd /d "%ROOT%"
if exist temp rmdir /s /q temp
call :PAUSE_IF_CLICKED
exit /b 1

REM Keep the window open when started by double-clicking in Explorer.
:PAUSE_IF_CLICKED
echo %CMDCMDLINE% | find /i "/c" >nul
if not errorlevel 1 pause
exit /b 0
