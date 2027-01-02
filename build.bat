@echo off
rem Builds SofaPad.exe with the C# compiler that comes with Windows. Nothing else is needed.
setlocal
cd /d "%~dp0"
set CSC="%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist build mkdir build
%CSC% /nologo /out:build\Art.exe /r:System.Drawing.dll src\Art.cs || exit /b 1
build\Art.exe build || exit /b 1
%CSC% /nologo /target:winexe /optimize+ /define:PUBLIC /out:build\SofaPad.exe /win32icon:build\app.ico /resource:build\app.ico,app.ico /resource:build\controller.png,controller.png /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Accessibility.dll /r:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" /r:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationClient.dll" /r:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationTypes.dll" /r:"%WINDIR%\System32\WinMetadata\Windows.Media.winmd" /r:"%WINDIR%\System32\WinMetadata\Windows.Foundation.winmd" /r:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.dll" /r:"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.WindowsRuntime.dll" src\DualSenseBattery.cs src\Health.cs src\Tester.cs src\Help.cs src\Smooth.cs src\Mouse.cs src\MouseWindow.cs src\Overlay.cs src\PadIcons.cs src\Theme.cs src\Customize.cs src\Keyboard.cs src\Sounds.cs src\Bigger.cs src\Panes.cs src\Profiles.cs src\Media.cs src\Info.cs || exit /b 1
echo Built build\SofaPad.exe
