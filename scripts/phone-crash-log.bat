@echo off
setlocal EnableDelayedExpansion
chcp 65001 >nul
title PersonalHub - phone crash log
call "%~dp0_common.bat"
if errorlevel 1 goto :abort

REM ===========================================================================
REM  phone-crash-log.bat -- collect the on-device crash evidence over adb.
REM
REM  WHY THIS EXISTS
REM  ---------------
REM  "The app just disappears" leaves nothing behind on screen. Android does
REM  keep it though: the crash buffer (logcat -b crash) and DropBox
REM  (data_app_crash) both survive even a native crash, and both are readable
REM  over adb without root. One run of this script is enough to tell a managed
REM  exception (C# stack) from a JVM/native abort (Java stack / SIGSEGV).
REM
REM  Usage:
REM      1. plug the phone in, allow USB debugging
REM      2. open the app, reproduce the crash
REM      3. run this script (or just tell the assistant: "phone is plugged in")
REM ===========================================================================

set "PKG=com.companyname.personalhub.client"

where adb >nul 2>&1
if errorlevel 1 (
    echo.
    echo [x] adb was not found in PATH.
    echo     Install the Android platform-tools first.
    echo.
    goto :abort
)

adb devices | findstr /R /C:"device$" >nul
if errorlevel 1 (
    echo.
    echo [x] No device visible in "adb devices".
    echo     Plug the phone in and allow USB debugging, then run again.
    echo.
    goto :abort
)

if not exist "%PH_ROOT%\logs" mkdir "%PH_ROOT%\logs"
for /f %%t in ('powershell -NoProfile -Command "Get-Date -f yyyyMMdd-HHmmss"') do set "TS=%%t"
set "OUT=%PH_ROOT%\logs\phone-crash-%TS%.txt"
set "TMP=%PH_ROOT%\logs\phone-crash-%TS%-raw.txt"

echo.
echo  Collecting crash evidence from %PKG%
echo.

REM ---- 1. crash buffer: survives a native abort, one entry per crash ----
echo 1. logcat -b crash
echo ===== logcat -b crash ===== > "%OUT%"
adb logcat -b crash -d >> "%OUT%" 2>&1

REM ---- 2. DropBox: Android keeps the last few app crashes here, so this can
REM         even show a crash that happened before the phone was plugged in ----
echo 2. dropbox data_app_crash
echo. >> "%OUT%"
echo ===== dumpsys dropbox data_app_crash ===== >> "%OUT%"
adb shell dumpsys dropbox --print data_app_crash >> "%OUT%" 2>&1

REM ---- 3. the last few thousand log lines, filtered down to what matters ----
echo 3. recent logcat
echo. >> "%OUT%"
echo ===== recent logcat (filtered) ===== >> "%OUT%"
adb logcat -d -t 4000 -v time > "%TMP%" 2>&1
findstr /i /c:"AndroidRuntime" /c:"personalhub" /c:"mono" /c:"FATAL" /c:"signal" "%TMP%" >> "%OUT%" 2>nul
del /q "%TMP%" >nul 2>&1

echo.
echo [OK] Saved: %OUT%
echo      Send this file back, or let the assistant read it from here.
echo.

:donescript
if not defined PH_NO_PAUSE pause
exit /b 0

:abort
if not defined PH_NO_PAUSE pause
exit /b 1
