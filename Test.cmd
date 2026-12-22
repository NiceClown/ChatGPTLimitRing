@echo off
setlocal
cd /d "%~dp0"
set "NET=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
"%NET%\csc.exe" /nologo /platform:x64 /target:exe /main:Test /out:UnitTests.exe /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:"%NET%\WPF\UIAutomationClient.dll" /r:"%NET%\WPF\UIAutomationTypes.dll" /r:"%NET%\WPF\WindowsBase.dll" src\Native.cs src\Taskbars.cs src\Ring.cs src\Limits.cs src\checks\UnitTests.cs
if errorlevel 1 exit /b 1
"%~dp0UnitTests.exe"
exit /b %errorlevel%
