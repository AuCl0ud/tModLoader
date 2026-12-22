@echo off
setlocal
cd /d "%~dp0"
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /optimize+ /codepage:65001 /target:winexe /out:Install-TML-1.4.6.2-Win64.exe /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll /resource:sources.lock,sources.lock /resource:port.lock,port.lock Installer.cs
exit /b %errorlevel%
