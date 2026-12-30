@echo off
rem Membuat rdp.exe dari rdp-cepat.cs dengan compiler bawaan Windows, lalu membukanya.
rem Simpan di folder yang sama dengan rdp-cepat.cs dan rdp.ico, lalu klik dua kali.
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Compiler .NET Framework 4 tidak ditemukan di PC ini.
    pause
    exit /b 1
)
if not exist "rdp-cepat.cs" (
    echo rdp-cepat.cs tidak ada di folder ini. Taruh build.cmd di folder yang sama.
    pause
    exit /b 1
)

set "IKON="
if exist "rdp.ico" (set "IKON=/win32icon:rdp.ico") else echo rdp.ico tidak ada, exe dibuat tanpa ikon.

"%CSC%" /nologo /target:winexe %IKON% /r:System.Web.Extensions.dll /out:rdp.exe rdp-cepat.cs
if errorlevel 1 (
    echo.
    echo Build gagal. Kalau aplikasinya masih terbuka, tutup dulu lalu ulangi.
    pause
    exit /b 1
)

echo Build berhasil: %CD%\rdp.exe
start "" "%CD%\rdp.exe"
