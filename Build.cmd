@echo off
setlocal
cd /d "%~dp0"
set "NET=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "CSC=%NET%\csc.exe"
set "OPT=/nologo /platform:x64 /optimize+ /target:winexe /win32manifest:src\app.manifest"
"%CSC%" %OPT% /out:ChatGPTLimitRing.exe /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:"%NET%\WPF\UIAutomationClient.dll" /r:"%NET%\WPF\UIAutomationTypes.dll" /r:"%NET%\WPF\WindowsBase.dll" src\Native.cs src\Taskbars.cs src\Ring.cs src\Limits.cs src\Program.cs src\Events.cs src\Lifetime.cs
if errorlevel 1 exit /b 1
"%CSC%" %OPT% /out:Stop.exe src\Control.cs
if errorlevel 1 exit /b 1
"%CSC%" %OPT% /define:RESTART /out:Restart.exe src\Control.cs
if errorlevel 1 exit /b 1
"%CSC%" %OPT% /r:Microsoft.CSharp.dll /out:Enable.exe src\Integration.cs
if errorlevel 1 exit /b 1
"%CSC%" %OPT% /r:Microsoft.CSharp.dll /define:DISABLE /out:Disable.exe src\Integration.cs
exit /b %errorlevel%
