@echo off
chcp 65001 >nul

tasklist /FI "IMAGENAME eq FrostBar.exe" 2>nul | find /I "FrostBar.exe" >nul
if not errorlevel 1 (
    echo FrostBar 仍在运行，它会再次隐藏原生任务栏或占用桌面分区文件。
    echo 请先退出 FrostBar，再运行本脚本。
    pause
    exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -Command "Add-Type 'using System; using System.Runtime.InteropServices; public class TB { [DllImport(\"user32.dll\")] public static extern IntPtr FindWindow(string c, string w); [DllImport(\"user32.dll\")] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string w); [DllImport(\"user32.dll\")] public static extern bool ShowWindow(IntPtr h, int n); [DllImport(\"user32.dll\")] public static extern bool IsWindowVisible(IntPtr h); }'; $h=[TB]::FindWindow('Shell_TrayWnd',$null); if($h -eq [IntPtr]::Zero){ exit 2 }; [TB]::ShowWindow($h,5)|Out-Null; $s=[IntPtr]::Zero; while(($s=[TB]::FindWindowEx([IntPtr]::Zero,$s,'Shell_SecondaryTrayWnd',$null)) -ne [IntPtr]::Zero){[TB]::ShowWindow($s,5)|Out-Null}; if(-not [TB]::IsWindowVisible($h)){ exit 3 }"

if errorlevel 1 (
    echo 恢复原生任务栏失败（错误码 %errorlevel%）。请确认 Explorer 正在运行，或重启 Explorer 后重试。
    pause
    exit /b %errorlevel%
)

powershell -NoProfile -ExecutionPolicy Bypass -Command "$root = Join-Path '%~dp0' 'DesktopZones'; $desk = [Environment]::GetFolderPath('Desktop'); $moved = 0; if (Test-Path $root) { Get-ChildItem -Path $root -Directory -ErrorAction SilentlyContinue | ForEach-Object { $zd = $_.FullName; Get-ChildItem -Path $zd -Force -ErrorAction SilentlyContinue | ForEach-Object { $name = $_.Name; $dst = Join-Path $desk $name; if (Test-Path $dst) { $base = [System.IO.Path]::GetFileNameWithoutExtension($name); $ext = if ($_.PSIsContainer) { '' } else { [System.IO.Path]::GetExtension($name) }; for ($n=2; $n -lt 999; $n++) { $cand = Join-Path $desk ('{0} ({1}){2}' -f $base, $n, $ext); if (-not (Test-Path $cand)) { $dst = $cand; break } } }; Move-Item -LiteralPath $_.FullName -Destination $dst -Force -ErrorAction SilentlyContinue; $moved++ }; if ((Get-ChildItem -Path $zd -Force -ErrorAction SilentlyContinue).Count -eq 0) { Remove-Item -LiteralPath $zd -Force -ErrorAction SilentlyContinue } } }; Write-Output ('已恢复原生任务栏；已将 {0} 个桌面分区文件归位到桌面。' -f $moved)"

timeout /t 3 >nul
