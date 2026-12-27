@echo off
rem Builds ControllerInfo.exe with the C# compiler that comes with Windows. Nothing else is needed.
setlocal
cd /d "%~dp0"
set CSC="%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist build mkdir build
%CSC% /nologo /out:build\Art.exe /r:System.Drawing.dll src\Art.cs || exit /b 1
build\Art.exe build || exit /b 1
%CSC% /nologo /target:winexe /optimize+ /define:PUBLIC /out:build\ControllerInfo.exe /win32icon:build\app.ico /resource:build\app.ico,app.ico /resource:build\controller.png,controller.png /r:System.Windows.Forms.dll /r:System.Drawing.dll src\DualSenseBattery.cs src\Health.cs src\Tester.cs src\Help.cs src\Smooth.cs src\Info.cs || exit /b 1
echo Built build\ControllerInfo.exe
