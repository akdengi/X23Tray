@echo off
rem Build with the .NET Framework 4.x compiler that ships with Windows (no SDK needed).
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe

rem The version in VERSION is embedded into both exes (Explorer -> Properties -> Details).
set VER=
set /p VER=<VERSION
if not defined VER (echo VERSION file is empty & exit /b 1)
if not exist .build mkdir .build
> ".build\AssemblyInfo.cs" echo using System.Reflection;
>> ".build\AssemblyInfo.cs" echo [assembly: AssemblyVersion("%VER%")]
>> ".build\AssemblyInfo.cs" echo [assembly: AssemblyFileVersion("%VER%")]
>> ".build\AssemblyInfo.cs" echo [assembly: AssemblyTitle("X23Tray")]
>> ".build\AssemblyInfo.cs" echo [assembly: AssemblyProduct("X23Tray")]
>> ".build\AssemblyInfo.cs" echo [assembly: AssemblyCompany("akdengi")]
>> ".build\AssemblyInfo.cs" echo [assembly: AssemblyCopyright("MIT License, 2026 akdengi")]
>> ".build\AssemblyInfo.cs" echo [assembly: AssemblyDescription("Tray indicator for EWEADN X23 series mice")]

"%CSC%" /nologo /codepage:65001 /optimize+ /target:winexe /out:X23Tray.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll X23Tray.cs .build\AssemblyInfo.cs || exit /b 1
rem Console build for diagnostics: X23Status.exe --status
"%CSC%" /nologo /codepage:65001 /optimize+ /target:exe /out:X23Status.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll X23Tray.cs .build\AssemblyInfo.cs || exit /b 1
echo OK %VER%
