# Converts Liquid Glass UI's original GLSL glass shader to a Direct3D 11 pixel shader, automatically.
#   1. extract   : copies the FRAGMENT/VERTEX template literals out of engine.ts unchanged (extract.mjs)
#   2. version   : '#version 300 es' -> '#version 310 es' (glslang needs ES 310+ for SPIR-V; same language)
#   3. glslang   : GLSL -> SPIR-V (OpenGL semantics, -G, auto-mapped locations and bindings)
#   4. SPIRV-Cross: SPIR-V -> HLSL shader model 5.0 (uniform names kept: the engine sets them by name)
#   5. entry fix : gl_FragCoord.y = uSize.y - SV_Position.y (GL counts rows from the bottom; nothing else changes)
#   6. fxc       : HLSL -> ps_5_0 bytecode (shaders\<name>.ps.cso), and the tiny vertex shader
# -Tools: a folder with glslang and SPIRV-Cross built from Khronos source, and extract.mjs. Not needed to build Classy:
# the results (shaders\*.hlsl, *.cso) are committed.
# Control glass (switch, slider thumb):
#   -Name control -Kit <Liquid Glass UI>\src\components\liquid-glass\controls\glass\runtime.ts
#   Its FRAGMENT reads vUv, not gl_FragCoord (no entry fix); its vertex shader is shaders\control.vs.hlsl.
param(
    [Parameter(Mandatory)][string]$Kit,  # <Liquid Glass UI>\src\components\liquid-glass\engine.ts
    [string]$Name = 'glass',
    [Parameter(Mandatory)][string]$Tools
)
$ErrorActionPreference = 'Continue' # native tools print warnings on stderr; exit codes are checked
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'shaders'
New-Item -ItemType Directory -Force $out | Out-Null
$glslang = Join-Path $Tools 'build-glslang\StandAlone\Release\glslang.exe'
$cross = Join-Path $Tools 'build-spirv-cross\Release\spirv-cross.exe'
$fxc = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin\*\x64\fxc.exe' | Sort-Object FullName | Select-Object -Last 1 -ExpandProperty FullName
function F([string]$ext) { Join-Path $out ($Name + $ext) }

node (Join-Path $Tools 'extract.mjs') $Kit $out $Name | Write-Host
(Get-Content (F '.frag') -Raw).Replace('#version 300 es', '#version 310 es') | Set-Content (F '.prep.frag') -NoNewline -Encoding ascii
& $glslang -G --auto-map-locations --auto-map-bindings -o (F '.frag.spv') (F '.prep.frag')
if ($LASTEXITCODE) { throw 'glslang failed' }
& $cross (F '.frag.spv') --hlsl --shader-model 50 --output (F '.ps50.hlsl')
if ($LASTEXITCODE) { throw 'SPIRV-Cross failed' }

$h = Get-Content (F '.ps50.hlsl') -Raw
$anchor = 'gl_FragCoord = stage_input.gl_FragCoord;'
if ($h.Contains($anchor)) {
    $h = $h.Replace($anchor, $anchor + "`n    gl_FragCoord.y = uSize.y - gl_FragCoord.y; // Classy: GL row origin (bottom) from D3D SV_Position (top)")
    Set-Content (F '.ps50.hlsl') $h -NoNewline -Encoding ascii
} elseif ($Name -eq 'glass') { throw 'entry anchor not found' }

& $fxc /nologo /T ps_5_0 /E main /O3 /Fo (F '.ps.cso') (F '.ps50.hlsl') 2>&1 | Where-Object { "$_" -match 'error' } | Write-Host
if ($LASTEXITCODE) { throw 'fxc ps_5_0 failed' }
$vs = if ($Name -eq 'glass') { 'fullscreen' } else { $Name }
& $fxc /nologo /T vs_5_0 /E main /O3 /Fo (Join-Path $out ($vs + '.vs.cso')) (Join-Path $out ($vs + '.vs.hlsl')) | Out-Null
if ($LASTEXITCODE) { throw 'fxc vs_5_0 failed' }
Get-ChildItem $out -Filter *.cso | ForEach-Object { Write-Host ('{0} {1} bytes' -f $_.Name, $_.Length) }
