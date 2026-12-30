@echo off
rem Compila o SaudeDisco.exe com o compilador que ja vem no Windows
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /codepage:65001 /optimize /platform:anycpu /warn:4 /win32manifest:app.manifest /out:SaudeDisco.exe SaudeDisco.cs Janela.cs Estatisticas.cs
