@echo off
REM Compila MelloIncrementales.exe en la raiz del repositorio
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%CSC%" /nologo /target:winexe /optimize+ /out:"%~dp0..\MelloIncrementales.exe" /r:"%FW%\System.Web.Extensions.dll" /r:"%FW%\Microsoft.VisualBasic.dll" /r:"%FW%\System.Windows.Forms.dll" /r:"%FW%\System.Management.dll" /r:"%FW%\System.Drawing.dll" "%~dp0MelloIncrementales.cs"
