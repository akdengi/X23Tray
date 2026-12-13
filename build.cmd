@echo off
rem Build with the .NET Framework 4.x compiler that ships with Windows (no SDK needed).
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /codepage:65001 /optimize+ /target:winexe /out:X23Tray.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll X23Tray.cs || exit /b 1
rem Console build for diagnostics: X23Status.exe --status
"%CSC%" /nologo /codepage:65001 /optimize+ /target:exe /out:X23Status.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll X23Tray.cs || exit /b 1
echo OK
