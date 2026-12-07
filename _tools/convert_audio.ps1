# 把 assets/sound 下的音效源文件转成游戏能播的 PCM wav。
#
# 游戏用 System.Media.SoundPlayer 播放，只认 PCM wav：
#  - OGG / MP3 要解码
#  - 浮点格式的 wav（format 3）也要转成 16bit PCM
#
# 需要 ffmpeg 在 PATH 里，或者用 -Ffmpeg 指定路径：
#   powershell -File _tools\convert_audio.ps1 -Ffmpeg "D:\Awork\ffmpeg\bin\ffmpeg.exe"
#
# 换素材：把新文件按下面的名字丢进 assets/sound/ 或 assets/sound/wav/，重跑本脚本。

param(
    [string]$Ffmpeg = "ffmpeg"
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$sound = Join-Path $root "assets/sound"
$out = Join-Path $sound "wav"

# 源文件（相对 assets/sound）→ 输出文件名。Trim 表示裁掉尾部静音。
$entries = @(
    @{ Source = "move";          Target = "se_move.wav" }
    @{ Source = "rotate";        Target = "se_rotate.wav" }
    @{ Source = "spin";          Target = "se_spin.wav" }
    @{ Source = "soft_drop";     Target = "se_soft.wav" }
    @{ Source = "hrad_drop";     Target = "se_hdrop.wav" }
    @{ Source = "hold";          Target = "se_hold.wav" }
    @{ Source = "lose";          Target = "se_lose.wav" }
    @{ Source = "clear_line";    Target = "se_clear_line.wav" }
    @{ Source = "clear_tetris";  Target = "se_clear_tetris.wav" }
    @{ Source = "clear_btb";     Target = "se_clear_btb.wav" }
    @{ Source = "win";           Target = "se_win.wav" }
    @{ Source = "garbage";       Target = "se_garbage.wav" }
    @{ Source = "wav/321";       Target = "se_countdown.wav"; Trim = $true }
    @{ Source = "wav/GO";        Target = "se_go.wav";        Trim = $true }
)

New-Item -ItemType Directory -Force -Path $out | Out-Null

foreach ($entry in $entries) {
    $source = $null
    foreach ($ext in @("ogg", "mp3", "wav")) {
        $candidate = Join-Path $sound ($entry.Source + "." + $ext)
        if (Test-Path $candidate) { $source = $candidate; break }
    }

    if (-not $source) {
        Write-Host ("skip (missing): " + $entry.Source)
        continue
    }

    $target = Join-Path $out $entry.Target
    $filters = @()
    if ($entry.Trim) { $filters += "silenceremove=stop_periods=-1:stop_duration=0.15:stop_threshold=-50dB" }
    $filters += "volume=1.0"
    $af = $filters -join ","

    & $Ffmpeg -y -loglevel error -i $source -af $af -ac 2 -ar 44100 -c:a pcm_s16le $target
    if ($LASTEXITCODE -ne 0) { throw ("convert failed: " + $source) }
    Write-Host ("ok: " + (Split-Path -Leaf $source) + " -> " + $entry.Target)
}

Write-Host ("done -> " + $out)
