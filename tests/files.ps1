# Uses the Files page like a person would: scan, open a drive, pick a folder with a running program in it, press Delete.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class M { [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e); [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r); [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow(); [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref P p); [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out R r);
public struct R { public int L, T, Ri, B; } public struct P { public int X, Y; }
public static void Click(int x, int y) { SetCursorPos(x, y); System.Threading.Thread.Sleep(200); mouse_event(2, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(80); mouse_event(4, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(900); } }
"@
function Shot($n) { $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $m = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($m); $g.CopyFromScreen(0, 0, 0, 0, $m.Size); $m.Save("$PSScriptRoot\$n.png") }

$root = 'C:\VoidClick'; New-Item "$root\Big Game\data" -ItemType Directory -Force | Out-Null; New-Item "$root\Keep me" -ItemType Directory -Force | Out-Null
fsutil file createnew "$root\Big Game\data\world.pak" 900000000 | Out-Null; fsutil file createnew "$root\Keep me\notes.txt" 5000000 | Out-Null
Copy-Item "$PSScriptRoot\SelfTest.exe" "$root\Big Game\BigGame.exe"; subst V: $root; Start-Process "$root\Big Game\BigGame.exe" idle -WindowStyle Hidden
$p = Start-Process "$PSScriptRoot\..\Void.exe" -PassThru; Start-Sleep 12; $p.Refresh(); $h = $p.MainWindowHandle
$o = New-Object M+P; [void][M]::ClientToScreen($h, [ref]$o); $c = New-Object M+R; [void][M]::GetClientRect($h, [ref]$c)
function At($x, $y) { [M]::Click($o.X + $x, $o.Y + $y) }
function Twice($x, $y) { [M]::SetCursorPos($o.X + $x, $o.Y + $y) | Out-Null; Start-Sleep -Milliseconds 200; 1..2 | ForEach-Object { [M]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [M]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 90 }; Start-Sleep 2 }
At 70 191; Start-Sleep 1; Shot 'files-empty'; At ($c.Ri - 86) 181
$t = 0; do { Start-Sleep 10; $t += 10; $p.Refresh(); $a = $p.TotalProcessorTime.TotalSeconds; Start-Sleep 5; $p.Refresh(); $busy = $p.TotalProcessorTime.TotalSeconds - $a } while ($busy -gt 1.2 -and $t -lt 420)
Twice 300 304; Shot 'files'; At 233 225
$n = @([IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -in 'Fixed', 'Removable' -and $_.IsReady }).Count
$w0 = $c.Ri - 216; $cw = [Math]::Min(300, ($w0 - 10 * ($n - 1)) / $n); At ([int](200 + ($n - 1) * ($cw + 10) + $cw / 2)) 117; Start-Sleep 2; At 300 304; Start-Sleep 1; At ($c.Ri - 101) 225; Start-Sleep 1; Shot 'files-ask'
$d = [M]::GetForegroundWindow(); $w = New-Object M+R; [void][M]::GetClientRect($d, [ref]$w); $q = New-Object M+P; [void][M]::ClientToScreen($d, [ref]$q); $asked = $d -ne $h -and $w.Ri -lt 700
if ($asked) { [M]::Click($q.X + $w.Ri - 99, $q.Y + $w.B - 42) }
Start-Sleep 8; Shot 'files-done'
$gone = -not (Test-Path "$root\Big Game"); $dead = -not (Get-Process BigGame -ErrorAction SilentlyContinue); $kept = Test-Path "$root\Keep me\notes.txt"; $ok = $asked -and $gone -and $dead -and $kept
"$(if ($ok) { 'PASS' } else { 'FAIL' }) clicking Delete on a folder with a running program (asked $asked, folder gone $gone, program closed $dead, its neighbour kept $kept)" | Tee-Object -Append "$PSScriptRoot\results.txt"
Stop-Process $p -Force -ErrorAction SilentlyContinue; Stop-Process -Name BigGame -Force -ErrorAction SilentlyContinue; subst V: /d; Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
if (-not $ok) { exit 1 }; exit 0
