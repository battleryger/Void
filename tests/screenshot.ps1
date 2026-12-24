# Opens the freshly built Void and photographs each page, to check how it really looks on Windows.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$p = Start-Process "$PSScriptRoot\..\Void.exe" -PassThru
Start-Sleep 14
function Shot($n) { $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $m = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($m); $g.CopyFromScreen(0, 0, 0, 0, $m.Size); $m.Save("$PSScriptRoot\$n.png") }
Shot orbit
foreach ($i in 2, 3, 7) { [Windows.Forms.SendKeys]::SendWait("^$i"); Start-Sleep 3; Shot "page$i" }
$p.Refresh(); $c = $p.TotalProcessorTime.TotalMilliseconds; [Windows.Forms.SendKeys]::SendWait("^1"); Start-Sleep 6; $p.Refresh()
"INFO Void running: $(-not $p.HasExited), Orbit used $([math]::Round(($p.TotalProcessorTime.TotalMilliseconds - $c) / 60, 1))% of one core, $([math]::Round($p.WorkingSet64 / 1MB)) MB RAM" | Tee-Object -Append "$PSScriptRoot\results.txt"
if ($p.HasExited) { exit 1 }; Stop-Process $p
if (Test-Path "$env:APPDATA\Void\log.txt") { Get-Content "$env:APPDATA\Void\log.txt" -TotalCount 40 }
# Small previews in the run's report, readable without downloading anything.
$jpg = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
foreach ($n in 'orbit', 'page2', 'page3', 'page7') {
  $src = [Drawing.Image]::FromFile("$PSScriptRoot\$n.png"); $w = 900; $m = New-Object Drawing.Bitmap $src, $w, ([int]($src.Height * $w / $src.Width))
  $e = New-Object Drawing.Imaging.EncoderParameters 1; $e.Param[0] = New-Object Drawing.Imaging.EncoderParameter ([Drawing.Imaging.Encoder]::Quality), 45L
  $o = New-Object IO.MemoryStream; $m.Save($o, $jpg, $e); "::notice title=$n::" + [Convert]::ToBase64String($o.ToArray())
}
