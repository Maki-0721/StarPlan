# 用 MiniMax-Music3 生成曲目。游戏里用的是主菜单曲和选人曲；开场、战斗和团战见 stable-audio-tracks.json。
# 用法：先启动 ComfyUI（端口 8189），再运行 .\generate-starplan-music.ps1 -AudioDir <ComfyUI 输出目录>\audio。曲目和提示词在 tracks.json。
# 输出 starplan3_<名字>_s<种子>_00001.flac，进度写到 generate.log。
param([Parameter(Mandatory)][string]$AudioDir)
$ErrorActionPreference = 'Stop'
$api = 'http://127.0.0.1:8189'
$log = Join-Path $PSScriptRoot 'generate.log'
function Write-Log($text) { $line = (Get-Date).ToString('MM-dd HH:mm:ss') + '  ' + $text; Add-Content -Path $log -Value $line -Encoding UTF8; $line }

$tracks = Get-Content (Join-Path $PSScriptRoot 'tracks.json') -Raw -Encoding UTF8 | ConvertFrom-Json
# 没写提示词的条目沿用上一条同名曲目的提示词，只换种子。
$last = @{}

foreach ($t in $tracks) {
    if ($t.caption) { $last[$t.name] = $t }
    $base = $last[$t.name]
    $caption = if ($t.caption) { $t.caption } else { $base.caption }
    $lyrics = if ($t.lyrics) { $t.lyrics } else { $base.lyrics }
    $prefix = 'audio/starplan3_' + $t.name + '_s' + $t.seed
    if (Get-ChildItem $AudioDir -Filter ('starplan3_' + $t.name + '_s' + $t.seed + '_*.flac') -ErrorAction SilentlyContinue) {
        Write-Log ("skip " + $t.name + " seed " + $t.seed + " (already done)"); continue
    }
    $prompt = @{
        '6'  = @{ class_type = 'UNETLoader'; inputs = @{ unet_name = 'minimax_music3_dit_int8_convrot.safetensors'; weight_dtype = 'default' } }
        '3'  = @{ class_type = 'CLIPLoader'; inputs = @{ clip_name = 'minimax_music3_text_encoder_pruned_int8_convrot.safetensors'; type = 'minimax'; device = 'default' } }
        '7'  = @{ class_type = 'VAELoader'; inputs = @{ vae_name = 'minimax_music3_dav.safetensors' } }
        '13' = @{ class_type = 'MiniMaxMusic3TextEncode'; inputs = @{ clip = @('3', 0); caption = $caption; lyrics = $lyrics; seed = [long]$t.seed; max_duration = [double]$t.seconds; cfg_scale = 1.7; top_k = 50 } }
        '10' = @{ class_type = 'ConditioningZeroOut'; inputs = @{ conditioning = @('13', 0) } }
        '15' = @{ class_type = 'EmptyMiniMaxMusic3LatentAudio'; inputs = @{ seconds = @('13', 1); batch_size = 1 } }
        '9'  = @{ class_type = 'KSampler'; inputs = @{ model = @('6', 0); positive = @('13', 0); negative = @('10', 0); latent_image = @('15', 0); seed = [long]$t.seed; steps = 30; cfg = 1.7; sampler_name = 'euler'; scheduler = 'simple'; denoise = 1.0 } }
        '42' = @{ class_type = 'VAEDecodeAudioTiled'; inputs = @{ samples = @('9', 0); vae = @('7', 0); tile_size = 1536; overlap = 64 } }
        '50' = @{ class_type = 'SaveAudio'; inputs = @{ audio = @('42', 0); filename_prefix = $prefix } }
    }
    $body = @{ prompt = $prompt; client_id = 'starplan' } | ConvertTo-Json -Depth 8
    $started = Get-Date
    Write-Log ("queue " + $t.name + " seed " + $t.seed + " (" + $t.seconds + " s)")
    $id = (Invoke-RestMethod -Method Post -Uri "$api/prompt" -Body ([Text.Encoding]::UTF8.GetBytes($body)) -ContentType 'application/json; charset=utf-8').prompt_id
    do {
        Start-Sleep -Seconds 20
        $history = Invoke-RestMethod -Uri "$api/history/$id"
        $entry = $history.$id
    } while (-not $entry)
    $status = $entry.status.status_str
    $files = @($entry.outputs.'50'.audio | ForEach-Object { $_.filename })
    Write-Log ("done " + $t.name + " seed " + $t.seed + " status=" + $status + " minutes=" + [Math]::Round(((Get-Date) - $started).TotalMinutes, 1) + " files=" + ($files -join ','))
}
Write-Log 'all tracks finished'

