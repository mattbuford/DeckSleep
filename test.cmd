@echo off
cd /d "%~dp0"
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /main:Tests /platform:x64 /codepage:65001 /out:Tests.exe DeckSleep.cs Tests.cs
if errorlevel 1 exit /b 1
Tests.exe
