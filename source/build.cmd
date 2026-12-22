@echo off
setlocal
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%fx%\csc.exe" set "fx=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
"%fx%\csc.exe" /nologo /target:exe /define:WINDOWS_UI /codepage:65001 /optimize+ /platform:anycpu /reference:"%fx%\WPF\PresentationCore.dll" /reference:"%fx%\WPF\PresentationFramework.dll" /reference:"%fx%\WPF\WindowsBase.dll" /reference:System.Xaml.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /resource:"%~dp0App.xaml",App.xaml /resource:"%~dp0..\LICENSE",LICENSE /out:"%~dp0..\DirNames.exe" "%~dp0DirNames.cs" "%~dp0Match.cs" "%~dp0MatchingRules.cs" "%~dp0Review.cs" "%~dp0ReviewWindow.cs" "%~dp0Plan.cs" "%~dp0WindowsFiles.cs" "%~dp0Rename.cs" "%~dp0Scan.cs" "%~dp0Direction.cs" "%~dp0Window.cs"
exit /b %errorlevel%
