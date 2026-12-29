[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Capture,
    [Parameter(Mandatory)][string]$Output,
    [string]$Ffmpeg = 'ffmpeg',
    [ValidateRange(1,2147483647)][int]$Fps = 24
)
$ErrorActionPreference = 'Stop'
$player = Join-Path $PSScriptRoot 'player.html'
if (!(Test-Path -LiteralPath $player)) { $player = Join-Path $PSScriptRoot '../../web/player.html' }
$html = Get-Content -Raw -LiteralPath $player
$marker = '<script id="recording" type="application/json">'
if (!$html.Contains("$marker</script>")) { throw 'The replay player does not support embedded frames.' }
$manifest = Get-Content -Raw -LiteralPath (Join-Path $Capture 'frames.jsonl')
$frames = [ordered]@{}
$timestamps = [Collections.Generic.List[double]]::new()
$last = -1
foreach ($line in ($manifest -split '\r?\n')) {
    if (!$line) { continue }
    $row = $line | ConvertFrom-Json
    if ($row.name -isnot [string] -or $row.name -cnotmatch '\A[0-9]+\.jpg\z' -or $frames.Contains($row.name)) { throw 'Invalid frame name.' }
    foreach ($field in 'elapsed','frame','seconds','world') {
        if ($row.$field -isnot [ValueType] -or $row.$field -is [bool] -or ![double]::IsFinite($row.$field)) {
            throw "Invalid frame field $field."
        }
    }
    if ($row.elapsed -lt 0 -or $row.elapsed -lt $last) { throw 'Invalid frame order.' }
    $last = $row.elapsed
    $timestamps.Add($last)
    $file = Get-Item -LiteralPath (Join-Path $Capture $row.name)
    if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked frames are unsupported.' }
    $frames[$row.name] = $file.FullName
}
if (!$frames.Count) { throw 'Empty capture.' }
$path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ([IO.Path]::GetExtension($path) -eq '.webm') {
    $program = Get-Command -Name $Ffmpeg -CommandType Application -ErrorAction Stop | Select-Object -First 1
    $info = [Diagnostics.ProcessStartInfo]::new($program.Source)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    foreach ($arg in @('-hide_banner','-loglevel','error','-n','-f','image2pipe','-framerate',"$Fps",
        '-vcodec','mjpeg','-i','pipe:0','-an','-c:v','libvpx','-threads','8','-deadline','good',
        '-cpu-used','4','-b:v','12M','-pix_fmt','yuv420p','-f','webm',$path)) {
        $info.ArgumentList.Add($arg)
    }
    $encoder = [Diagnostics.Process]::Start($info)
    try {
        $stream = $encoder.StandardInput.BaseStream
        # Hold the last observed frame across stalls and preserve the real camera timing.
        $index = -1
        $paths = @($frames.Values)
        $lastFrame = [math]::Ceiling(($last - $timestamps[0]) * $Fps)
        try {
            for ($n=0; $n -le $lastFrame; $n++) {
                $when = $timestamps[0] + $n / $Fps
                $previous = $index
                while ($index+1 -lt $paths.Count -and $timestamps[$index+1] -le $when) { $index++ }
                if ($previous -ne $index) { $jpeg = [IO.File]::ReadAllBytes($paths[$index]) }
                $stream.Write($jpeg,0,$jpeg.Length)
            }
        } finally {
            $encoder.StandardInput.Close()
            $encoder.WaitForExit()
        }
        if ($encoder.ExitCode) { throw "Video encoding failed with exit code $($encoder.ExitCode)." }
    } finally { $encoder.Dispose() }
    Get-Item -LiteralPath $path | Select-Object FullName, Length
    return
}
if ([IO.Path]::GetExtension($path) -ne '.html') { throw 'Choose an .html or .webm output path.' }
if ($PSBoundParameters.ContainsKey('Fps') -or $PSBoundParameters.ContainsKey('Ffmpeg')) {
    throw 'Fps and Ffmpeg apply only to WebM export.'
}
# Keep arbitrary manifest text inside the inert JSON element. Never include the session logs.
$encoded = ConvertTo-Json -InputObject $manifest -Compress -EscapeHandling EscapeHtml
$split = $html.IndexOf($marker, [StringComparison]::Ordinal) + $marker.Length
$file = [IO.File]::Open($path, [IO.FileMode]::CreateNew)
try {
    $writer = [IO.StreamWriter]::new($file)
    try {
        $writer.Write($html.Substring(0,$split))
        $writer.Write('{"manifest":' + $encoded + ',"frames":{')
        $separator = ''
        foreach ($entry in $frames.GetEnumerator()) {
            # Names are digits plus .jpg. Base64 contains neither quotes nor HTML delimiters.
            $writer.Write($separator + '"' + $entry.Key + '":"')
            $writer.Write([Convert]::ToBase64String([IO.File]::ReadAllBytes($entry.Value)))
            $writer.Write('"')
            $separator = ','
        }
        $writer.Write('}}')
        $writer.Write($html.Substring($split))
    }
    finally { $writer.Dispose() }
} finally { $file.Dispose() }
Get-Item -LiteralPath $path | Select-Object FullName, Length
