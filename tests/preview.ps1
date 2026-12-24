# Puts one small screenshot into the run's report in pieces, readable without a download.
param($name)
Add-Type -AssemblyName System.Drawing
$jpg = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
$src = [Drawing.Image]::FromFile("$PSScriptRoot\$name.png"); $q = 60
do { $m = New-Object Drawing.Bitmap $src, 860, ([int]($src.Height * 860 / $src.Width)); $e = New-Object Drawing.Imaging.EncoderParameters 1; $e.Param[0] = New-Object Drawing.Imaging.EncoderParameter ([Drawing.Imaging.Encoder]::Quality), ([long]$q); $o = New-Object IO.MemoryStream; $m.Save($o, $jpg, $e); $s = [Convert]::ToBase64String($o.ToArray()); $q -= 7 } while ($s.Length -gt 39000 -and $q -gt 5)
for ($i = 0; $i * 3900 -lt $s.Length; $i++) { "::notice title=$name-$i::" + $s.Substring($i * 3900, [Math]::Min(3900, $s.Length - $i * 3900)) }
