@echo off
chcp 65001 >nul
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo 未找到系统 .NET Framework csc.exe 编译器
    pause
    exit /b 1
)
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /utf8output ^
    /win32manifest:app.manifest ^
    /win32icon:app.ico ^
    /resource:app.ico,app.ico ^
    /resource:logo.png,logo.png ^
    "/out:Cool Shot.exe" ^
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
    AssemblyInfo.cs Program.cs NativeMethods.cs ConfigManager.cs Lang.cs IconHelper.cs Annotation.cs CaptureOverlayForm.cs LongCaptureForm.cs AudioRecorder.cs ScreenRecorder.cs RecordPreviewForm.cs PinForm.cs HotkeySettingsForm.cs TrayApplicationContext.cs
if errorlevel 1 (
    echo 编译失败
    pause
    exit /b 1
)
echo 编译成功: Cool Shot.exe