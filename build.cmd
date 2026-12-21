@echo off
rem Buduje oba programy kompilatorami wbudowanymi w Windows. Wynik: folder dist.
rem Klient wymaga funkcji Windows ".NET Framework 3.5" (tylko do budowania).
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework
if not exist dist mkdir dist
"%FW%\v3.5\csc.exe" /nologo /noconfig /codepage:65001 /target:winexe /platform:anycpu /optimize+ /win32icon:ikony\klient.ico /resource:ikony\klient.ico,ikona.ico /resource:shared\jezyki.txt,jezyki.txt /out:dist\AgentXP-Klient.exe /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll shared\*.cs client\*.cs || exit /b 1
"%FW%\v4.0.30319\csc.exe" /nologo /noconfig /codepage:65001 /target:winexe /platform:anycpu /optimize+ /win32icon:ikony\serwer.ico /resource:ikony\serwer.ico,ikona.ico /resource:shared\jezyki.txt,jezyki.txt /out:dist\AgentXP-Serwer.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll shared\*.cs server\*.cs || exit /b 1
echo Gotowe: dist\AgentXP-Klient.exe i dist\AgentXP-Serwer.exe
