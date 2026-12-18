@echo off
REM Compila Aurora.exe en la raiz del repositorio. Solo lo usa quien desarrolla: Aurora.exe va compilado en el
REM repositorio y los demas lo reciben tal cual al actualizar, sin compilar nada en su equipo.
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319

REM La v1.2 (MelloIncrementales), al actualizarse, llama a este script si no encuentra su .exe. No se compila
REM nada en ese caso: la actualizacion avisa de un error y basta con abrir Aurora.exe, que ya ha llegado.
if exist "%~dp0..\MelloIncrementales.old.exe" exit /b 1

"%CSC%" /nologo /target:winexe /optimize+ /win32icon:"%~dp0aurora.ico" /out:"%~dp0..\Aurora.exe" /r:"%FW%\System.Web.Extensions.dll" /r:"%FW%\Microsoft.VisualBasic.dll" /r:"%FW%\System.Windows.Forms.dll" /r:"%FW%\System.Drawing.dll" "%~dp0Aurora.cs"
