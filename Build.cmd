@echo off
setlocal
cd /d "%~dp0"
python scripts\restore.py
if errorlevel 1 exit /b 1
set "FX=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
rem Use the installed .NET Framework when the developer targeting pack is absent.
"%FX%\MSBuild.exe" src\CH270Monitor\CH270Monitor.csproj /nologo /verbosity:minimal /p:Configuration=Release /p:_TargetFrameworkDirectories="%FX%" /p:_FullFrameworkReferenceAssemblyPaths="%FX%"
exit /b %errorlevel%
