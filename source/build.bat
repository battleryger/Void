@echo off
rem Rebuilds Void.exe with the C# compiler that is already part of Windows.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32res:void.res /out:..\Void.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xml.dll /r:System.ServiceProcess.dll *.cs
if errorlevel 1 (echo Build failed.) else (echo Built Void.exe)
if "%1"=="" pause
