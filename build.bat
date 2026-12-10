@echo off
chcp 65001 >nul
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set WPF=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF
set ICON_ARG=
if exist "%~dp0FrostBar.ico" set ICON_ARG=/win32icon:"%~dp0FrostBar.ico"
set MANIFEST_ARG=
if exist "%~dp0FrostBar.manifest" set MANIFEST_ARG=/win32manifest:"%~dp0FrostBar.manifest"
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu %ICON_ARG% %MANIFEST_ARG% /out:"%~dp0FrostBar.exe" ^
  /r:System.dll ^
  /r:System.Core.dll ^
  /r:System.Drawing.dll ^
  /r:System.Windows.Forms.dll ^
  /r:System.Xaml.dll ^
  /r:"%WPF%\WindowsBase.dll" ^
  /r:"%WPF%\PresentationCore.dll" ^
  /r:"%WPF%\PresentationFramework.dll" ^
  "%~dp0AssemblyInfo.cs" "%~dp0NativeAndConfig.cs" "%~dp0FrostedSurface.cs" "%~dp0BarCatPet.cs" "%~dp0DesktopStackPopup.cs" "%~dp0ControlCenterPopup.cs" "%~dp0WindowPreviewPopup.cs" "%~dp0SystemTrayPopup.cs" "%~dp0AllAppsPopup.cs" "%~dp0StartMenuPopup.cs" "%~dp0FloatingOrbWindow.cs" "%~dp0RadialWheelPopup.cs" "%~dp0GlassAltTabWindow.cs" "%~dp0MusicVisualizerWindow.cs" "%~dp0WeatherWidgetWindow.cs" "%~dp0PomodoroWidgetWindow.cs" "%~dp0DesktopZoneManager.cs" "%~dp0SettingsPopup.cs" "%~dp0FrostBarApp.cs"
if %errorlevel% neq 0 (
    echo Build failed!
    if not defined CI pause
    exit /b 1
)
echo Build succeeded: %~dp0FrostBar.exe
