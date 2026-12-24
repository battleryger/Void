# Ends a throwaway app by clicking through Void the way a person would.
param($exe, $label)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class M { [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e); [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r); [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow(); [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref P p); [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out R r);
public struct R { public int L, T, Ri, B; } public struct P { public int X, Y; }
public static void Click(int x, int y) { SetCursorPos(x, y); System.Threading.Thread.Sleep(200); mouse_event(2, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(80); mouse_event(4, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(900); } }
"@
function Shot($n) { $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $m = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($m); $g.CopyFromScreen(0, 0, 0, 0, $m.Size); $m.Save("$PSScriptRoot\$n.png") }
Remove-Item "$env:APPDATA\Void\log.txt" -ErrorAction SilentlyContinue
Copy-Item "$PSScriptRoot\SelfTest.exe" "$PSScriptRoot\AAClick.exe" -Force
$kids = 1..2 | ForEach-Object { Start-Process "$PSScriptRoot\AAClick.exe" 'ram' -PassThru -WindowStyle Hidden }
$p = Start-Process $exe -PassThru; Start-Sleep 12; $p.Refresh(); $h = $p.MainWindowHandle
$o = New-Object M+P; [void][M]::ClientToScreen($h, [ref]$o); $c = New-Object M+R; [void][M]::GetClientRect($h, [ref]$c)
[M]::Click($o.X + 70, $o.Y + 149); Start-Sleep 2
[M]::Click($o.X + 300, $o.Y + 180); Start-Sleep 1; Shot "click-$label-1"
[M]::Click($o.X + $c.Ri - 316 + 85, $o.Y + 252); Start-Sleep 1; Shot "click-$label-2"
$d = [M]::GetForegroundWindow(); $w = New-Object M+R; [void][M]::GetClientRect($d, [ref]$w); $q = New-Object M+P; [void][M]::ClientToScreen($d, [ref]$q)
$isDialog = $d -ne $h -and $w.Ri -lt 600
if ($isDialog) { [M]::Click($q.X + $w.Ri - 24 - 75, $q.Y + $w.B - 24 - 18) }
Start-Sleep 6; Shot "click-$label-3"
$left = @(Get-Process AAClick -ErrorAction SilentlyContinue).Count
"INFO clicking End app in $label`: window $($c.Ri)x$($c.B), dialog shown: $isDialog, copies still running: $left of 2" | Tee-Object -Append "$PSScriptRoot\results.txt"
Stop-Process -Name AAClick -Force -ErrorAction SilentlyContinue; Stop-Process $p -Force -ErrorAction SilentlyContinue; Start-Sleep 2
if (Test-Path "$env:APPDATA\Void\log.txt") { Get-Content "$env:APPDATA\Void\log.txt" -TotalCount 14 | ForEach-Object { "LOG $label $_" } | Tee-Object -Append "$PSScriptRoot\results.txt" }
if (-not $isDialog -or $left -ne 0) { exit 1 }
exit 0
