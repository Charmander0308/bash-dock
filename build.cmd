@echo off
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /codepage:65001 /win32icon:"%~dp0BashDock.ico" /out:"%~dp0BashDock.exe" "%~dp0BashDock.cs"
