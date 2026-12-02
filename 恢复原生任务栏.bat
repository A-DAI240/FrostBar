@echo off
chcp 65001 >nul
powershell -NoProfile -Command "Add-Type 'using System; using System.Runtime.InteropServices; public class TB { [DllImport(\"user32.dll\")] public static extern IntPtr FindWindow(string c, string w); [DllImport(\"user32.dll\")] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string w); [DllImport(\"user32.dll\")] public static extern bool ShowWindow(IntPtr h, int n); }'; $h=[TB]::FindWindow('Shell_TrayWnd',$null); if($h -ne [IntPtr]::Zero){[TB]::ShowWindow($h,5)|Out-Null}; $s=[IntPtr]::Zero; while(($s=[TB]::FindWindowEx([IntPtr]::Zero,$s,'Shell_SecondaryTrayWnd',$null)) -ne [IntPtr]::Zero){[TB]::ShowWindow($s,5)|Out-Null}"
echo 已恢复 Windows 10 原生任务栏! (Windows 10 native taskbar restored!)
timeout /t 2 >nul
