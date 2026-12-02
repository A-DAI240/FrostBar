@echo off
chcp 65001 >nul

tasklist /FI "IMAGENAME eq FrostBar.exe" 2>nul | find /I "FrostBar.exe" >nul
if not errorlevel 1 (
    echo FrostBar 仍在运行，它会再次隐藏原生任务栏。
    echo 请先退出 FrostBar，再运行本脚本。
    pause
    exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -Command "Add-Type 'using System; using System.Runtime.InteropServices; public class TB { [DllImport(\"user32.dll\")] public static extern IntPtr FindWindow(string c, string w); [DllImport(\"user32.dll\")] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string w); [DllImport(\"user32.dll\")] public static extern bool ShowWindow(IntPtr h, int n); [DllImport(\"user32.dll\")] public static extern bool IsWindowVisible(IntPtr h); }'; $h=[TB]::FindWindow('Shell_TrayWnd',$null); if($h -eq [IntPtr]::Zero){ exit 2 }; [TB]::ShowWindow($h,5)|Out-Null; $s=[IntPtr]::Zero; while(($s=[TB]::FindWindowEx([IntPtr]::Zero,$s,'Shell_SecondaryTrayWnd',$null)) -ne [IntPtr]::Zero){[TB]::ShowWindow($s,5)|Out-Null}; if(-not [TB]::IsWindowVisible($h)){ exit 3 }"

if errorlevel 1 (
    echo 恢复失败（错误码 %errorlevel%）。请确认 Explorer 正在运行，或重启 Explorer 后重试。
    pause
    exit /b %errorlevel%
)

echo 已恢复 Windows 原生任务栏。
timeout /t 2 >nul
